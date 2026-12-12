using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BarberApp.API.Controllers;
using BarberApp.Application.DTOs;
using BarberApp.Domain.Entities;
using BarberApp.Infrastructure.Data;
using BarberApp.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BarberApp.IntegrationTests.Infrastructure;

internal enum RegistrationFailure
{
    None,
    RoleRejected,
    BeforeIdentityWrite,
    AfterProfileWrite
}

internal sealed class RegistrationApiScenario : IAsyncDisposable
{
    public const string Password = "ONLY-FOR-TESTS-Password1";
    private readonly AgendaPostgresScenario _database;
    private readonly WebApplicationFactory<ServicosController> _factory;
    private readonly FailureState _failure;

    private RegistrationApiScenario(AgendaPostgresScenario database, bool barber, RegistrationFailure failure)
    {
        _database = database;
        IsBarber = barber;
        _failure = new FailureState(failure, Email, Name, Role);
        var interceptor = new RegistrationFailureInterceptor(_failure);
        _factory = new BarberAppApiFactory().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("BootstrapAdmin:Enabled", "false");
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<AppDbContext>();
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options
                    .UseNpgsql(database.ConnectionString, postgres =>
                        postgres.MigrationsHistoryTable("__EFMigrationsHistory", database.Schema))
                    .AddInterceptors(interceptor));
                if (failure == RegistrationFailure.RoleRejected)
                {
                    services.RemoveAll<UserManager<ApplicationUser>>();
                    services.AddScoped<UserManager<ApplicationUser>>(provider => new RejectingRoleUserManager(provider, _failure));
                }
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new NoRemoteClients());
            });
        });
        try
        {
            Client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        }
        catch
        {
            _factory.Dispose();
            throw;
        }
    }

    public bool IsBarber { get; }
    public string Email { get; } = $"registration-{Guid.NewGuid():N}@example.test";
    public string Name { get; } = $"ONLY-FOR-TESTS-{Guid.NewGuid():N}"[..30];
    public string Phone => "11999990001";
    public string Role => IsBarber ? "Barbeiro" : "Cliente";
    public HttpClient Client { get; }
    public bool FailureTriggered => _failure.Triggered;

    public static async Task<RegistrationApiScenario> CriarAsync(bool barber, RegistrationFailure failure = RegistrationFailure.None)
    {
        var database = await AgendaPostgresScenario.CriarAsync();
        RegistrationApiScenario? scenario = null;
        try
        {
            scenario = new RegistrationApiScenario(database, barber, failure);
            await scenario.SeedPreviousAsync();
            return scenario;
        }
        catch
        {
            if (scenario is not null) await scenario.DisposeAsync();
            else await database.DisposeAsync();
            throw;
        }
    }

    public AppDbContext CriarContexto() => _database.CriarContexto();
    public void ArmFailure() => _failure.Armed = true;

    public async Task<SendResult> RegisterAsync(string? password = null, string? apiKey = BarberAppApiFactory.ApiKey,
        string? jwtRole = "Admin")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, IsBarber ? "/api/barbeiros" : "/api/Auth/registro");
        if (apiKey is not null) request.Headers.Add("X-API-Key", apiKey);
        if (IsBarber && jwtRole is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", CreateJwt(jwtRole));
        request.Content = IsBarber
            ? JsonContent.Create(new CriarBarbeiroComLoginRequest(Name, Email, Phone, password ?? Password, null))
            : JsonContent.Create(new RegistroRequest(Name, Email, Phone, password ?? Password));

        // TestServer pode propagar exceções não tratadas. O recorte exige consistência,
        // não escolhe um novo status/corpo HTTP para falhas de infraestrutura.
        try
        {
            return new SendResult(await Client.SendAsync(request), null);
        }
        catch (Exception exception)
        {
            return new SendResult(null, exception);
        }
    }

    public async Task<HttpResponseMessage> LoginAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/Auth/login");
        request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
        request.Content = JsonContent.Create(new LoginRequest(Email, Password));
        return await Client.SendAsync(request);
    }

    public async Task<string> CaptureAsync()
    {
        await using var context = CriarContexto();
        // Somente campos não secretos. Nunca inclui senha, hash, token ou security stamp.
        var users = await context.Users.AsNoTracking().OrderBy(user => user.Id)
            .Select(user => new { user.Id, user.Email, user.UserName, user.NomeCompleto, user.BarbeiroId }).ToListAsync();
        var roles = await context.UserRoles.AsNoTracking().OrderBy(role => role.UserId).ThenBy(role => role.RoleId)
            .Select(role => new { role.UserId, role.RoleId }).ToListAsync();
        var clients = await context.Clientes.AsNoTracking().OrderBy(client => client.Id)
            .Select(client => new { client.Id, client.Nome, client.Email, client.Telefone, client.CridoEm, client.AtualizadoEm }).ToListAsync();
        // Sem filtro Ativo: um barbeiro residual desativado também viola a especificação.
        var barbers = await context.Barbeiros.AsNoTracking().OrderBy(barber => barber.Id)
            .Select(barber => new { barber.Id, barber.Nome, barber.Telefone, barber.Foto, barber.Ativo, barber.CridoEm, barber.AtualizadoEm }).ToListAsync();
        return JsonSerializer.Serialize(new { users, roles, clients, barbers });
    }

    private async Task SeedPreviousAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var email = $"previous-{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser { NomeCompleto = "ONLY-FOR-TESTS-PREVIOUS", Email = email, UserName = email };
        var created = await manager.CreateAsync(user, Password);
        if (!created.Succeeded) throw new InvalidOperationException("ONLY-FOR-TESTS-SEED-IDENTITY-FAILED");
        var assigned = await manager.AddToRoleAsync(user, "Cliente");
        if (!assigned.Succeeded) throw new InvalidOperationException("ONLY-FOR-TESTS-SEED-ROLE-FAILED");
        context.Clientes.Add(new Cliente(user.NomeCompleto, email, "11999990002"));
        await context.SaveChangesAsync();
    }

    private static string CreateJwt(string role)
    {
        var token = new JwtSecurityToken(issuer: "BarberApp.IntegrationTests", audience: "BarberApp.IntegrationTests",
            claims: new[] { new Claim(ClaimTypes.Role, role), new Claim(ClaimTypes.NameIdentifier, "ONLY-FOR-TESTS-ADMIN") },
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new Microsoft.IdentityModel.Tokens.SigningCredentials(
                new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes("integration-tests-secret-key-with-at-least-32-characters")),
                Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        try
        {
            await _factory.DisposeAsync();
        }
        finally
        {
            await _database.DisposeAsync();
        }
    }

    internal sealed record SendResult(HttpResponseMessage? Response, Exception? Failure) : IDisposable
    {
        public void Dispose() => Response?.Dispose();
    }

    private sealed class FailureState(RegistrationFailure mode, string email, string name, string role)
    {
        public RegistrationFailure Mode { get; } = mode;
        public string Email { get; } = email;
        public string Name { get; } = name;
        public string Role { get; } = role;
        public bool Armed { get; set; }
        public bool Triggered { get; set; }
    }

    private sealed class RegistrationFailureInterceptor(FailureState state) : SaveChangesInterceptor
    {
        private bool _profilePending;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var context = eventData.Context;
            if (!state.Armed || context is null) return ValueTask.FromResult(result);
            if (state.Mode == RegistrationFailure.BeforeIdentityWrite && context.ChangeTracker.Entries<ApplicationUser>()
                .Any(entry => entry.State == EntityState.Added && entry.Entity.Email == state.Email))
            {
                state.Triggered = true;
                throw new DbUpdateException("ONLY-FOR-TESTS-IDENTITY-WRITE-FAILED");
            }
            _profilePending = state.Mode == RegistrationFailure.AfterProfileWrite &&
                (context.ChangeTracker.Entries<Cliente>().Any(entry => entry.State == EntityState.Added && entry.Entity.Email == state.Email) ||
                 context.ChangeTracker.Entries<Barbeiro>().Any(entry => entry.State == EntityState.Added && entry.Entity.Nome == state.Name));
            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (_profilePending)
            {
                _profilePending = false;
                state.Triggered = true;
                throw new DbUpdateException("ONLY-FOR-TESTS-AFTER-PROFILE-WRITE-FAILED");
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class RejectingRoleUserManager(IServiceProvider services, FailureState state)
        : UserManager<ApplicationUser>(
            services.GetRequiredService<IUserStore<ApplicationUser>>(),
            services.GetRequiredService<IOptions<IdentityOptions>>(),
            services.GetRequiredService<IPasswordHasher<ApplicationUser>>(),
            services.GetServices<IUserValidator<ApplicationUser>>(),
            services.GetServices<IPasswordValidator<ApplicationUser>>(),
            services.GetRequiredService<ILookupNormalizer>(),
            services.GetRequiredService<IdentityErrorDescriber>(), services,
            services.GetRequiredService<ILogger<UserManager<ApplicationUser>>>())
    {
        public override Task<IdentityResult> AddToRoleAsync(ApplicationUser user, string role)
        {
            if (state.Armed && user.Email == state.Email && role == state.Role)
            {
                state.Triggered = true;
                return Task.FromResult(IdentityResult.Failed(new IdentityError
                {
                    Code = "ONLY-FOR-TESTS-ROLE-REJECTED",
                    Description = "ONLY-FOR-TESTS-ROLE-REJECTED"
                }));
            }
            return base.AddToRoleAsync(user, role);
        }
    }

    private sealed class NoRemoteClients : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
    }
}
