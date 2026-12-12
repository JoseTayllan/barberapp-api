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
using Microsoft.IdentityModel.Tokens;

namespace BarberApp.IntegrationTests.Infrastructure;

internal enum ProfileUpdateFailure
{
    None,
    UpdateRejected,
    BeforeIdentityWrite,
    AfterIdentityWrite,
    BeforeDomainWrite,
    AfterDomainWrite
}

internal sealed class ProfileUpdateApiScenario : IAsyncDisposable
{
    public const string Password = "ONLY-FOR-TESTS-Password1";
    private readonly AgendaPostgresScenario _database;
    private readonly WebApplicationFactory<ServicosController> _factory;
    private readonly FailureState _failure;

    private ProfileUpdateApiScenario(AgendaPostgresScenario database, string role, ProfileUpdateFailure failure)
    {
        _database = database;
        Role = role;
        _failure = new FailureState(failure);
        var interceptor = new UpdateFailureInterceptor(_failure);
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
                if (failure == ProfileUpdateFailure.UpdateRejected)
                {
                    services.RemoveAll<UserManager<ApplicationUser>>();
                    services.AddScoped<UserManager<ApplicationUser>>(provider => new RejectingUpdateUserManager(provider, _failure));
                }
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new NoRemoteClients());
            });
        });
        try
        {
            Client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            Client.Timeout = TimeSpan.FromSeconds(30);
        }
        catch
        {
            _factory.Dispose();
            throw;
        }
    }

    public string Role { get; }
    public string Email { get; } = $"profile-{Guid.NewGuid():N}@example.test";
    public string OriginalName => "ONLY-FOR-TESTS-ORIGINAL";
    public string OriginalPhone => "11999990001";
    public string NewName => "ONLY-FOR-TESTS-UPDATED";
    public string NewPhone => "11999990009";
    public string UserId { get; private set; } = null!;
    public Guid? ClienteId { get; private set; }
    public Guid? BarbeiroId { get; private set; }
    public string OtherUserId { get; private set; } = null!;
    public string OtherEmail { get; private set; } = null!;
    public Guid OtherBarbeiroId { get; private set; }
    public HttpClient Client { get; }
    public bool FailureTriggered => _failure.Triggered;

    public static async Task<ProfileUpdateApiScenario> CriarAsync(string role,
        ProfileUpdateFailure failure = ProfileUpdateFailure.None)
    {
        if (role is not ("Cliente" or "Barbeiro" or "Admin")) throw new ArgumentOutOfRangeException(nameof(role));
        var database = await AgendaPostgresScenario.CriarAsync();
        ProfileUpdateApiScenario? scenario = null;
        try
        {
            scenario = new ProfileUpdateApiScenario(database, role, failure);
            await scenario.SeedAsync();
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

    public async Task PrepararAusenciaAsync(string missing)
    {
        await using var context = CriarContexto();
        if (missing == "Cliente")
        {
            context.Clientes.Remove(await context.Clientes.SingleAsync(client => client.Id == ClienteId));
        }
        else
        {
            var user = await context.Users.SingleAsync(user => user.Id == UserId);
            user.BarbeiroId = missing == "BarbeiroSemVinculo" ? null : Guid.NewGuid();
        }
        await context.SaveChangesAsync();
    }

    public async Task<SendResult> UpdateAsync(string? apiKey = BarberAppApiFactory.ApiKey,
        bool jwt = true, bool unknownUser = false, bool forgedMetadata = false, string? phone = null)
    {
        using var request = CreateRequest(HttpMethod.Put, "/api/perfil", apiKey, jwt, unknownUser, forgedMetadata);
        request.Content = forgedMetadata
            ? JsonContent.Create(new
            {
                nomeCompleto = NewName,
                telefone = phone ?? NewPhone,
                id = OtherUserId,
                email = OtherEmail,
                barbeiroId = OtherBarbeiroId,
                roles = new[] { "Admin" }
            })
            : JsonContent.Create(new AtualizarPerfilRequest(NewName, phone ?? NewPhone));
        try
        {
            return new SendResult(await Client.SendAsync(request), null);
        }
        catch (Exception exception)
        {
            // O contrato público de erro de infraestrutura é um recorte separado.
            return new SendResult(null, exception);
        }
    }

    public async Task<HttpResponseMessage> GetAsync(bool forgedMetadata = false)
    {
        using var request = CreateRequest(HttpMethod.Get, "/api/perfil", BarberAppApiFactory.ApiKey,
            jwt: true, unknownUser: false, forgedMetadata: forgedMetadata);
        return await Client.SendAsync(request);
    }

    public async Task<HttpResponseMessage> LoginAsync()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/Auth/login");
        request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
        request.Content = JsonContent.Create(new LoginRequest(Email, Password));
        return await Client.SendAsync(request);
    }

    public async Task<string> CaptureAsync(bool onlyOthers = false)
    {
        await using var context = CriarContexto();
        // Exclui credenciais, hashes, tokens e stamps para não imprimi-los em falhas.
        var users = await context.Users.AsNoTracking().Where(user => !onlyOthers || user.Id != UserId)
            .OrderBy(user => user.Id).Select(user => new
            {
                user.Id,
                user.Email,
                user.UserName,
                user.NomeCompleto,
                user.BarbeiroId
            }).ToListAsync();
        var roles = await context.UserRoles.AsNoTracking().Where(role => !onlyOthers || role.UserId != UserId)
            .OrderBy(role => role.UserId).ThenBy(role => role.RoleId)
            .Select(role => new { role.UserId, role.RoleId }).ToListAsync();
        var clients = await context.Clientes.AsNoTracking().Where(client => !onlyOthers || client.Id != ClienteId)
            .OrderBy(client => client.Id).Select(client => new
            {
                client.Id,
                client.Nome,
                client.Email,
                client.Telefone,
                client.CridoEm,
                client.AtualizadoEm
            }).ToListAsync();
        var barbers = await context.Barbeiros.AsNoTracking().Where(barber => !onlyOthers || barber.Id != BarbeiroId)
            .OrderBy(barber => barber.Id).Select(barber => new
            {
                barber.Id,
                barber.Nome,
                barber.Telefone,
                barber.Foto,
                barber.Ativo,
                barber.CridoEm,
                barber.AtualizadoEm
            }).ToListAsync();
        return JsonSerializer.Serialize(new { users, roles, clients, barbers });
    }

    private HttpRequestMessage CreateRequest(HttpMethod method, string path, string? apiKey, bool jwt,
        bool unknownUser, bool forgedMetadata)
    {
        var request = new HttpRequestMessage(method, path);
        if (apiKey is not null) request.Headers.Add("X-API-Key", apiKey);
        if (jwt)
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, unknownUser ? "ONLY-FOR-TESTS-MISSING-USER" : UserId),
                new Claim(ClaimTypes.Role, Role),
                new Claim(ClaimTypes.Name, OriginalName),
                new Claim(ClaimTypes.Email, forgedMetadata ? OtherEmail : Email),
                new Claim("BarbeiroId", (forgedMetadata ? OtherBarbeiroId : BarbeiroId ?? Guid.Empty).ToString())
            };
            var token = new JwtSecurityToken(issuer: "BarberApp.IntegrationTests", audience: "BarberApp.IntegrationTests",
                claims: claims, expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new SigningCredentials(new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes("integration-tests-secret-key-with-at-least-32-characters")), SecurityAlgorithms.HmacSha256));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        }
        return request;
    }

    private async Task SeedAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var otherEmail = $"other-client-{Guid.NewGuid():N}@example.test";
        var otherUser = await CreateUserAsync(manager, "ONLY-FOR-TESTS-OTHER-CLIENT", otherEmail, "Cliente");
        OtherUserId = otherUser.Id;
        OtherEmail = otherEmail;
        context.Clientes.Add(new Cliente(otherUser.NomeCompleto, otherEmail, "11999990002"));
        var otherBarber = new Barbeiro("ONLY-FOR-TESTS-OTHER-BARBER", "11999990003", "ONLY-FOR-TESTS-PHOTO");
        context.Barbeiros.Add(otherBarber);
        await context.SaveChangesAsync();
        OtherBarbeiroId = otherBarber.Id;
        await CreateUserAsync(manager, otherBarber.Nome, $"other-barber-{Guid.NewGuid():N}@example.test",
            "Barbeiro", otherBarber.Id);
        if (Role == "Cliente")
        {
            var target = new Cliente(OriginalName, Email, OriginalPhone);
            context.Clientes.Add(target);
            ClienteId = target.Id;
        }
        else if (Role == "Barbeiro")
        {
            var target = new Barbeiro(OriginalName, OriginalPhone, "ONLY-FOR-TESTS-TARGET-PHOTO");
            context.Barbeiros.Add(target);
            BarbeiroId = target.Id;
        }
        await context.SaveChangesAsync();
        var user = await CreateUserAsync(manager, OriginalName, Email, Role, BarbeiroId);
        UserId = user.Id;
        _failure.UserId = UserId;
        _failure.ClienteId = ClienteId;
        _failure.BarbeiroId = BarbeiroId;
    }

    private static async Task<ApplicationUser> CreateUserAsync(UserManager<ApplicationUser> manager,
        string name, string email, string role, Guid? barberId = null)
    {
        var user = new ApplicationUser { NomeCompleto = name, Email = email, UserName = email, BarbeiroId = barberId };
        if (!(await manager.CreateAsync(user, Password)).Succeeded)
            throw new InvalidOperationException("ONLY-FOR-TESTS-USER-SEED-FAILED");
        if (!(await manager.AddToRoleAsync(user, role)).Succeeded)
            throw new InvalidOperationException("ONLY-FOR-TESTS-ROLE-SEED-FAILED");
        return user;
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

    private sealed class FailureState(ProfileUpdateFailure mode)
    {
        public ProfileUpdateFailure Mode { get; } = mode;
        public string UserId { get; set; } = string.Empty;
        public Guid? ClienteId { get; set; }
        public Guid? BarbeiroId { get; set; }
        public bool Armed { get; set; }
        public bool Triggered { get; set; }
    }

    private sealed class UpdateFailureInterceptor(FailureState state) : SaveChangesInterceptor
    {
        private bool _afterPending;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!state.Armed || eventData.Context is not { } context) return ValueTask.FromResult(result);
            var identity = context.ChangeTracker.Entries<ApplicationUser>()
                .Any(entry => entry.State == EntityState.Modified && entry.Entity.Id == state.UserId);
            var domain = context.ChangeTracker.Entries<Cliente>()
                .Any(entry => entry.State == EntityState.Modified && entry.Entity.Id == state.ClienteId) ||
                context.ChangeTracker.Entries<Barbeiro>()
                .Any(entry => entry.State == EntityState.Modified && entry.Entity.Id == state.BarbeiroId);
            if ((state.Mode == ProfileUpdateFailure.BeforeIdentityWrite && identity) ||
                (state.Mode == ProfileUpdateFailure.BeforeDomainWrite && domain))
            {
                state.Triggered = true;
                throw new DbUpdateException("ONLY-FOR-TESTS-PROFILE-BEFORE-WRITE-FAILED");
            }
            _afterPending = (state.Mode == ProfileUpdateFailure.AfterIdentityWrite && identity) ||
                (state.Mode == ProfileUpdateFailure.AfterDomainWrite && domain);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData,
            int result, CancellationToken cancellationToken = default)
        {
            if (_afterPending)
            {
                _afterPending = false;
                state.Triggered = true;
                throw new DbUpdateException("ONLY-FOR-TESTS-PROFILE-AFTER-WRITE-FAILED");
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class RejectingUpdateUserManager(IServiceProvider services, FailureState state)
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
        public override Task<IdentityResult> UpdateAsync(ApplicationUser user)
        {
            if (state.Armed && user.Id == state.UserId)
            {
                state.Triggered = true;
                return Task.FromResult(IdentityResult.Failed(new IdentityError
                {
                    Code = "ONLY-FOR-TESTS-UPDATE-REJECTED",
                    Description = "ONLY-FOR-TESTS-UPDATE-REJECTED"
                }));
            }
            return base.UpdateAsync(user);
        }
    }

    private sealed class NoRemoteClients : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
    }
}
