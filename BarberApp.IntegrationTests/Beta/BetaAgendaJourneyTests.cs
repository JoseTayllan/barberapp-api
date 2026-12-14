using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BarberApp.API.Controllers;
using BarberApp.Domain.Enums;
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
using Xunit;

namespace BarberApp.IntegrationTests.Beta;

public sealed class BetaAgendaJourneyTests
{
    [PostgresFact]
    public async Task JornadaBeta_DeveIntegrarCadastroExpedienteReservaConfirmacaoECancelamento()
    {
        await using var scenario = await Cenario.CriarAsync();
        var admin = await scenario.LoginAsync(Cenario.AdminEmail, "Admin", "Admin de teste");

        var servico = await scenario.JsonAsync(HttpMethod.Post, "/api/Servicos", HttpStatusCode.Created,
            new { nome = "Corte beta de teste", preco = 40.99m, duracaoMinutos = 30, descricao = "ONLY-FOR-TESTS" }, admin);
        var servicoId = servico.GetProperty("id").GetGuid();
        Assert.Equal(40.99m, servico.GetProperty("preco").GetDecimal());
        Assert.Equal(30, servico.GetProperty("duracaoMinutos").GetInt32());

        var profissional = await scenario.JsonAsync(HttpMethod.Post, "/api/Barbeiros", HttpStatusCode.Created,
            new
            {
                nomeCompleto = "Barbeiro beta de teste",
                email = Cenario.BarbeiroEmail,
                telefone = "11999990001",
                senha = Cenario.SenhaFicticia,
                foto = (string?)null
            }, admin);
        var barbeiroId = profissional.GetProperty("barbeiroId").GetGuid();
        Assert.NotEqual(Guid.Empty, barbeiroId);
        Assert.Equal(Cenario.BarbeiroEmail, profissional.GetProperty("email").GetString());
        Assert.False(string.IsNullOrWhiteSpace(profissional.GetProperty("userId").GetString()));
        var barbeiro = await scenario.LoginAsync(Cenario.BarbeiroEmail, "Barbeiro", "Barbeiro beta de teste");
        var claimsBarbeiro = new JwtSecurityTokenHandler().ReadJwtToken(barbeiro);
        Assert.Equal(barbeiroId, Guid.Parse(Assert.Single(claimsBarbeiro.Claims, claim => claim.Type == "BarbeiroId").Value));

        var diaLocal = DateTime.SpecifyKind(DateTime.UtcNow.Date.AddDays(14), DateTimeKind.Unspecified);
        var dataReservaLocal = diaLocal.AddHours(10);
        var diaSemana = ((DiaSemana)diaLocal.DayOfWeek).ToString();
        var expediente = await scenario.JsonAsync(HttpMethod.Post,
            $"/api/barbeiros/{barbeiroId}/disponibilidades", HttpStatusCode.Created,
            new { diaSemana, horarioInicio = "09:00", horarioFim = "12:00" }, barbeiro);
        Assert.Equal(diaSemana, expediente.GetProperty("diaSemana").GetString());
        Assert.Equal("09:00", expediente.GetProperty("horarioInicio").GetString());
        Assert.Equal("12:00", expediente.GetProperty("horarioFim").GetString());
        Assert.True(expediente.GetProperty("ativo").GetBoolean());

        var catalogo = await scenario.JsonAsync(HttpMethod.Get, "/api/Servicos", HttpStatusCode.OK);
        Assert.Equal(servicoId, Assert.Single(catalogo.EnumerateArray()).GetProperty("id").GetGuid());
        var profissionais = await scenario.JsonAsync(HttpMethod.Get, "/api/Barbeiros", HttpStatusCode.OK);
        Assert.Equal(barbeiroId, Assert.Single(profissionais.EnumerateArray()).GetProperty("id").GetGuid());

        var cadastro = await scenario.JsonAsync(HttpMethod.Post, "/api/Auth/registro", HttpStatusCode.OK,
            new
            {
                nomeCompleto = "Cliente beta de teste",
                email = Cenario.ClienteEmail,
                telefone = "11999990002",
                password = Cenario.SenhaFicticia
            });
        var cliente = Cenario.ValidarAutenticacao(cadastro, "Cliente", Cenario.ClienteEmail, "Cliente beta de teste");
        var perfil = await scenario.JsonAsync(HttpMethod.Get, "/api/Clientes/meu-perfil", HttpStatusCode.OK, token: cliente);
        var clienteId = perfil.GetProperty("id").GetGuid();
        Assert.Equal(Cenario.ClienteEmail, perfil.GetProperty("email").GetString());
        Assert.Equal("11999990002", perfil.GetProperty("telefone").GetString());

        var caminhoHorarios = $"/api/Agendamentos/horarios-disponiveis?barbeiroId={barbeiroId}&servicoId={servicoId}" +
            $"&data={diaLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";
        ValidarHorario(await scenario.JsonAsync(HttpMethod.Get, caminhoHorarios, HttpStatusCode.OK), disponivel: true);

        // O contrato de criação recebe o relógio de Brasília sem Z/offset; a resposta deve estar em UTC.
        var reserva = await scenario.JsonAsync(HttpMethod.Post, "/api/Agendamentos", HttpStatusCode.Created,
            new
            {
                barbeiroId,
                servicoId,
                dataHora = dataReservaLocal.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
                observacao = "ONLY-FOR-TESTS-BETA-BOOKING"
            }, cliente);
        var reservaId = reserva.GetProperty("id").GetGuid();
        Assert.Equal("Pendente", reserva.GetProperty("status").GetString());
        Assert.Equal(40.99m, reserva.GetProperty("precoAgendado").GetDecimal());
        var dataUtc = TimeZoneInfo.ConvertTimeToUtc(dataReservaLocal,
            TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time"));
        Assert.Equal(dataUtc, reserva.GetProperty("dataHora").GetDateTime());
        Assert.Equal(DateTimeKind.Utc, reserva.GetProperty("dataHora").GetDateTime().Kind);

        var agendaCliente = await scenario.JsonAsync(HttpMethod.Get, "/api/Agendamentos", HttpStatusCode.OK, token: cliente);
        ValidarReserva(Assert.Single(agendaCliente.EnumerateArray()), reservaId, "Pendente", dataUtc);
        var original = await scenario.CapturarReservaAsync(reservaId);
        Assert.Equal(clienteId, original.ClienteId);
        Assert.Equal(barbeiroId, original.BarbeiroId);
        Assert.Equal(servicoId, original.ServicoId);
        Assert.Equal(40.99m, original.PrecoAgendado);
        Assert.Equal(30, original.DuracaoAgendadaMinutos);
        Assert.Equal("ONLY-FOR-TESTS-BETA-BOOKING", original.Observacao);
        ValidarHorario(await scenario.JsonAsync(HttpMethod.Get, caminhoHorarios, HttpStatusCode.OK), disponivel: false);

        await scenario.SemConteudoAsync(HttpMethod.Patch, $"/api/Agendamentos/{reservaId}/confirmar", admin);
        var agendaBarbeiro = await scenario.JsonAsync(HttpMethod.Get, "/api/Agendamentos", HttpStatusCode.OK, token: barbeiro);
        ValidarReserva(Assert.Single(agendaBarbeiro.EnumerateArray()), reservaId, "Confirmado", dataUtc);
        Assert.Equal(original, await scenario.CapturarReservaAsync(reservaId));

        await scenario.SemConteudoAsync(HttpMethod.Patch, $"/api/Agendamentos/{reservaId}/cancelar", cliente);
        var agendaFinal = await scenario.JsonAsync(HttpMethod.Get, "/api/Agendamentos", HttpStatusCode.OK, token: cliente);
        ValidarReserva(Assert.Single(agendaFinal.EnumerateArray()), reservaId, "Cancelado", dataUtc);
        Assert.Equal(original, await scenario.CapturarReservaAsync(reservaId));
        ValidarHorario(await scenario.JsonAsync(HttpMethod.Get, caminhoHorarios, HttpStatusCode.OK), disponivel: true);
        await using var contextoFinal = scenario.CriarContexto();
        Assert.Empty(await contextoFinal.Pagamentos.AsNoTracking().ToListAsync());
    }

    private static void ValidarHorario(JsonElement horarios, bool disponivel)
    {
        var horario = Assert.Single(horarios.EnumerateArray(), item => item.GetProperty("horario").GetString() == "10:00");
        Assert.Equal(disponivel, horario.GetProperty("disponivel").GetBoolean());
    }

    private static void ValidarReserva(JsonElement reserva, Guid id, string status, DateTime dataUtc)
    {
        Assert.Equal(id, reserva.GetProperty("id").GetGuid());
        Assert.Equal("Cliente beta de teste", reserva.GetProperty("nomeCliente").GetString());
        Assert.Equal("Barbeiro beta de teste", reserva.GetProperty("nomeBarbeiro").GetString());
        Assert.Equal("Corte beta de teste", reserva.GetProperty("nomeServico").GetString());
        Assert.Equal(40.99m, reserva.GetProperty("precoServico").GetDecimal());
        Assert.Equal(40.99m, reserva.GetProperty("precoAgendado").GetDecimal());
        Assert.Equal(dataUtc, reserva.GetProperty("dataHora").GetDateTime());
        Assert.Equal(status, reserva.GetProperty("status").GetString());
    }

    private sealed class Cenario : IAsyncDisposable
    {
        public const string SenhaFicticia = "ONLY-FOR-TESTS-Beta1!";
        public const string AdminEmail = "admin-beta@example.test";
        public const string BarbeiroEmail = "barbeiro-beta@example.test";
        public const string ClienteEmail = "cliente-beta@example.test";
        private readonly AgendaPostgresScenario _database;
        private readonly WebApplicationFactory<ServicosController> _factory;
        private readonly HttpClient _client;

        private Cenario(AgendaPostgresScenario database)
        {
            _database = database;
            _factory = new BarberAppApiFactory().WithWebHostBuilder(builder =>
            {
                builder.UseSetting("BootstrapAdmin:Enabled", "false");
                builder.UseSetting("ConnectionStrings:DefaultConnection", database.ConnectionString);
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["BootstrapAdmin:Enabled"] = "false",
                        ["ConnectionStrings:DefaultConnection"] = database.ConnectionString
                    }));
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<AppDbContext>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseNpgsql(database.ConnectionString,
                        postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", database.Schema)));
                    services.RemoveAll<IHttpClientFactory>();
                    services.AddSingleton<IHttpClientFactory>(new ProvedorHttpProibido());
                });
            });
            try
            {
                _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
                _client.Timeout = TimeSpan.FromSeconds(30);
            }
            catch
            {
                _factory.Dispose();
                throw;
            }
        }

        public static async Task<Cenario> CriarAsync()
        {
            var database = await AgendaPostgresScenario.CriarAsync();
            Cenario? scenario = null;
            try
            {
                scenario = new Cenario(database);
                // Única preparação direta: administrador inicial fictício. O restante da jornada usa HTTP.
                using var scope = scenario._factory.Services.CreateScope();
                var manager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = new ApplicationUser { NomeCompleto = "Admin de teste", Email = AdminEmail, UserName = AdminEmail };
                var created = await manager.CreateAsync(user, SenhaFicticia);
                Assert.True(created.Succeeded, "ONLY-FOR-TESTS-ADMIN-SEED-FAILED");
                var assigned = await manager.AddToRoleAsync(user, "Admin");
                Assert.True(assigned.Succeeded, "ONLY-FOR-TESTS-ADMIN-ROLE-FAILED");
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

        public async Task<ReservaImutavel> CapturarReservaAsync(Guid id)
        {
            await using var context = CriarContexto();
            var reserva = await context.Agendamentos.AsNoTracking().SingleAsync(item => item.Id == id);
            return new ReservaImutavel(reserva.ClienteId, reserva.BarbeiroId, reserva.ServicoId, reserva.DataHora,
                reserva.PrecoAgendado, reserva.DuracaoAgendadaMinutos, reserva.Observacao, reserva.CridoEm);
        }

        public async Task<string> LoginAsync(string email, string role, string nome)
        {
            var login = await JsonAsync(HttpMethod.Post, "/api/Auth/login", HttpStatusCode.OK,
                new { email, password = SenhaFicticia });
            return ValidarAutenticacao(login, role, email, nome);
        }

        public static string ValidarAutenticacao(JsonElement body, string role, string email, string nome)
        {
            Assert.Equal(email, body.GetProperty("email").GetString());
            Assert.Equal(nome, body.GetProperty("nome").GetString());
            Assert.Equal(new[] { role }, body.GetProperty("roles").EnumerateArray().Select(item => item.GetString()).ToArray());
            var token = body.GetProperty("token").GetString();
            Assert.False(string.IsNullOrWhiteSpace(token));
            return token!;
        }

        public async Task<JsonElement> JsonAsync(HttpMethod method, string path, HttpStatusCode status,
            object? payload = null, string? token = null)
        {
            using var response = await EnviarAsync(method, path, payload, token);
            Assert.Equal(status, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.Clone();
        }

        public async Task SemConteudoAsync(HttpMethod method, string path, string token)
        {
            using var response = await EnviarAsync(method, path, token: token);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        }

        private async Task<HttpResponseMessage> EnviarAsync(HttpMethod method, string path, object? payload = null,
            string? token = null)
        {
            using var request = new HttpRequestMessage(method, path);
            request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
            if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (payload is not null) request.Content = JsonContent.Create(payload);
            return await _client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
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

    private sealed record ReservaImutavel(Guid ClienteId, Guid BarbeiroId, Guid ServicoId, DateTime DataHora,
        decimal? PrecoAgendado, int? DuracaoAgendadaMinutos, string? Observacao, DateTime CriadoEm);

    private sealed class ProvedorHttpProibido : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
    }

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BARBERAPP_TEST_POSTGRES")))
                Skip = "Defina BARBERAPP_TEST_POSTGRES para PostgreSQL isolado; nunca use o banco real.";
        }
    }
}
