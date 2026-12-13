using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BarberApp.API.Controllers;
using BarberApp.Application.DTOs;
using BarberApp.Domain.Entities;
using BarberApp.Infrastructure.Data;
using BarberApp.Infrastructure.Identity;
using BarberApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BarberApp.IntegrationTests.Identity;

public sealed class AuthExpirationConsistencyTests
{
    [PostgresTheory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(12)]
    public async Task Registro_DeveInformarMesmoInstanteDeExpiracaoDoJwt_SemAlterarContrato(int hours)
    {
        await using var scenario = await Cenario.CriarAsync(hours);
        var before = DateTime.UtcNow;
        using var response = await scenario.Client.PostAsJsonAsync("/api/Auth/registro",
            new RegistroRequest(scenario.Name, scenario.Email, scenario.Phone, Cenario.Password));
        var after = DateTime.UtcNow;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var context = scenario.CriarContexto();
        var user = await context.Users.AsNoTracking().SingleAsync(user => user.Email == scenario.Email);
        var profile = await context.Clientes.AsNoTracking().SingleAsync(client => client.Email == scenario.Email);
        Assert.Equal(scenario.Name, profile.Nome);
        Assert.Equal(scenario.Phone, profile.Telefone);
        await ValidarRespostaAsync(response, scenario, "Cliente", user.Id, null, hours, before, after);
    }

    [PostgresTheory]
    [InlineData("Cliente", 1)]
    [InlineData("Cliente", 8)]
    [InlineData("Cliente", 12)]
    [InlineData("Barbeiro", 1)]
    [InlineData("Barbeiro", 8)]
    [InlineData("Barbeiro", 12)]
    [InlineData("Admin", 1)]
    [InlineData("Admin", 8)]
    [InlineData("Admin", 12)]
    public async Task Login_DeveInformarMesmoInstanteDeExpiracaoDoJwt_ParaCadaRole(string role, int hours)
    {
        await using var scenario = await Cenario.CriarAsync(hours);
        var (userId, barberId) = await scenario.PrepararUsuarioAsync(role);
        var before = DateTime.UtcNow;
        using var response = await scenario.Client.PostAsJsonAsync("/api/Auth/login",
            new LoginRequest(scenario.Email, Cenario.Password));
        var after = DateTime.UtcNow;

        await ValidarRespostaAsync(response, scenario, role, userId, barberId, hours, before, after);
    }

    private static async Task ValidarRespostaAsync(HttpResponseMessage response, Cenario scenario,
        string role, string userId, Guid? barberId, int hours, DateTime before, DateTime after)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var body = json.RootElement;
        Assert.Equal(new[] { "email", "expiraEm", "nome", "roles", "token" },
            body.EnumerateObject().Select(property => property.Name).OrderBy(name => name).ToArray());
        Assert.Equal(scenario.Name, body.GetProperty("nome").GetString());
        Assert.Equal(scenario.Email, body.GetProperty("email").GetString());
        Assert.Equal(new[] { role }, body.GetProperty("roles").EnumerateArray().Select(value => value.GetString()).ToArray());

        // A chave é fictícia. Nunca adicionar token/chave às mensagens de asserção.
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(body.GetProperty("token").GetString(), new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Cenario.SigningKey)),
            ValidateIssuer = true,
            ValidIssuer = "BarberApp.IntegrationTests",
            ValidateAudience = true,
            ValidAudience = "BarberApp.IntegrationTests",
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }
        }, out var validated);
        var jwt = Assert.IsType<JwtSecurityToken>(validated);
        Assert.Equal(SecurityAlgorithms.HmacSha256, jwt.Header.Alg);
        Assert.Equal(userId, Assert.Single(principal.Claims, claim => claim.Type == ClaimTypes.NameIdentifier).Value);
        Assert.Equal(scenario.Email, Assert.Single(principal.Claims, claim => claim.Type == ClaimTypes.Email).Value);
        Assert.Equal(new[] { role }, principal.Claims.Where(claim => claim.Type == ClaimTypes.Role).Select(claim => claim.Value).ToArray());
        if (barberId.HasValue)
            Assert.Equal(barberId.Value.ToString(), Assert.Single(principal.Claims, claim => claim.Type == "BarbeiroId").Value);
        else
            Assert.DoesNotContain(principal.Claims, claim => claim.Type == "BarbeiroId");

        // Comprova o override da configuração antes de verificar expiraEm.
        // O emissor atual serializa exp em segundos inteiros; não depende de iat ou sleeps.
        var expiration = long.Parse(Assert.Single(jwt.Claims, claim => claim.Type == JwtRegisteredClaimNames.Exp).Value,
            CultureInfo.InvariantCulture);
        // Margem somente para a checagem auxiliar de duração: o relógio do host pode ajustar
        // alguns segundos para trás. A igualdade entre resposta e exp abaixo continua exata.
        var first = before <= after ? before : after;
        var last = before <= after ? after : before;
        Assert.InRange(expiration, new DateTimeOffset(first.AddHours(hours).AddSeconds(-2)).ToUnixTimeSeconds(),
            new DateTimeOffset(last.AddHours(hours).AddSeconds(2)).ToUnixTimeSeconds());
        var observedExpiry = DateTimeOffset.FromUnixTimeSeconds(expiration).UtcDateTime;
        Assert.Equal(observedExpiry, jwt.ValidTo);
        var reportedExpiry = body.GetProperty("expiraEm").GetDateTime();
        Assert.Equal(DateTimeKind.Utc, reportedExpiry.Kind);
        Assert.Equal(observedExpiry, reportedExpiry);
    }

    private sealed class Cenario : IAsyncDisposable
    {
        public const string Password = "ONLY-FOR-TESTS-Password1";
        public const string SigningKey = "integration-tests-secret-key-with-at-least-32-characters";
        private readonly AgendaPostgresScenario _database;
        private readonly WebApplicationFactory<ServicosController> _factory;

        private Cenario(AgendaPostgresScenario database, int hours)
        {
            _database = database;
            var configuredHours = hours.ToString(CultureInfo.InvariantCulture);
            _factory = new BarberAppApiFactory().WithWebHostBuilder(builder =>
            {
                builder.UseSetting("BootstrapAdmin:Enabled", "false");
                builder.UseSetting("JwtSettings:ExpiracaoHoras", configuredHours);
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["JwtSettings:ExpiracaoHoras"] = configuredHours }));
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<AppDbContext>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseNpgsql(database.ConnectionString,
                        postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", database.Schema)));
                    services.RemoveAll<IHttpClientFactory>();
                    services.AddSingleton<IHttpClientFactory>(new SemClienteRemoto());
                });
            });
            try
            {
                Client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
                Client.Timeout = TimeSpan.FromSeconds(30);
                Client.DefaultRequestHeaders.Add("X-API-Key", BarberAppApiFactory.ApiKey);
            }
            catch
            {
                _factory.Dispose();
                throw;
            }
        }

        public string Name => "ONLY-FOR-TESTS-EXPIRATION";
        public string Email { get; } = $"expiry-{Guid.NewGuid():N}@example.test";
        public string Phone => "11999990001";
        public HttpClient Client { get; }
        public AppDbContext CriarContexto() => _database.CriarContexto();

        public static async Task<Cenario> CriarAsync(int hours)
        {
            var database = await AgendaPostgresScenario.CriarAsync();
            try
            {
                return new Cenario(database, hours);
            }
            catch
            {
                await database.DisposeAsync();
                throw;
            }
        }

        public async Task<(string UserId, Guid? BarberId)> PrepararUsuarioAsync(string role)
        {
            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Guid? barberId = null;
            if (role == "Barbeiro")
            {
                var barber = new Barbeiro(Name, Phone, null);
                context.Barbeiros.Add(barber);
                barberId = barber.Id;
            }
            else if (role == "Cliente")
            {
                context.Clientes.Add(new Cliente(Name, Email, Phone));
            }
            await context.SaveChangesAsync();
            var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { NomeCompleto = Name, Email = Email, UserName = Email, BarbeiroId = barberId };
            Assert.True((await manager.CreateAsync(user, Password)).Succeeded, "Falha no seed fictício do Identity.");
            Assert.True((await manager.AddToRoleAsync(user, role)).Succeeded, "Falha no seed fictício da role.");
            return (user.Id, barberId);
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
    }

    private sealed class SemClienteRemoto : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
    }

    private sealed class PostgresTheoryAttribute : TheoryAttribute
    {
        public PostgresTheoryAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BARBERAPP_TEST_POSTGRES")))
                Skip = "Defina BARBERAPP_TEST_POSTGRES para o banco isolado WSL; nunca use o banco real.";
        }
    }
}
