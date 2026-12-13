using System.Collections.Concurrent;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BarberApp.Domain.Entities;
using BarberApp.Domain.Enums;
using BarberApp.Domain.Interfaces;
using BarberApp.Infrastructure.Data;
using BarberApp.Infrastructure.Repositories;
using BarberApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BarberApp.IntegrationTests.Payments;

public sealed class PagamentoErrorPrivacyTests
{
    private const string MensagemGenerica = "Não foi possível processar o pagamento.";
    private const string DiagnosticoFicticio = "ONLY-FOR-TESTS-PRIVATE-DIAGNOSTIC";
    private const string CausaFicticia = "ONLY-FOR-TESTS-INNER-DIAGNOSTIC";
    private const string ControleLogger = "ONLY-FOR-TESTS-LOGGER-CONTROL";

    [Theory]
    [InlineData("Testing", "gateway")]
    [InlineData("Development", "gateway")]
    [InlineData("Testing", "consulta")]
    [InlineData("Development", "consulta")]
    [InlineData("Testing", "inclusao")]
    [InlineData("Development", "inclusao")]
    [InlineData("Testing", "atualizacao")]
    [InlineData("Development", "atualizacao")]
    public async Task Processar_DeveOcultarFalhaInesperada_PreservandoContratoLegado(string ambiente, string falha)
    {
        using var scenario = new Cenario(ambiente, falha);
        await scenario.PrepararAsync();
        using var response = await scenario.ProcessarAsync();
        // O capturador precisa estar ativo; providers desligados não provam sigilo dos logs.
        scenario.ValidarControleLogger();
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        using var json = JsonDocument.Parse(body);
        Assert.Equal(new[] { "mensagem" }, json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(MensagemGenerica, json.RootElement.GetProperty("mensagem").GetString());
        var headers = string.Join("\n", response.Headers.Concat(response.Content.Headers)
            .Select(header => $"{header.Key}: {string.Join(", ", header.Value)}"));
        foreach (var texto in new[] { body, headers, string.Join("\n", scenario.Logs.Entradas) })
        {
            Assert.DoesNotContain(DiagnosticoFicticio, texto);
            Assert.DoesNotContain(CausaFicticia, texto);
            Assert.DoesNotContain("InvalidOperationException", texto);
            Assert.DoesNotContain("DbUpdateException", texto);
            Assert.DoesNotContain(" at BarberApp.", texto);
        }
        // Não exige rollback: falha no gateway pode ocorrer depois da primeira gravação.
    }

    [Fact]
    public async Task Processar_DevePreservar200EContrato_QuandoPagamentoForAprovado()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ProcessarAsync();
        await scenario.ValidarResultadoAsync(response, aprovado: true);
    }

    [Fact]
    public async Task Processar_DevePreservar200Recusado_QuandoGatewayRecusarSemException()
    {
        using var scenario = new Cenario(resultadoAprovado: false);
        await scenario.PrepararAsync();
        using var response = await scenario.ProcessarAsync();
        await scenario.ValidarResultadoAsync(response, aprovado: false);
    }

    [Fact]
    public async Task Processar_DevePreservarRecusaDeNegocio_QuandoPagamentoJaEstiverAprovado()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync(pagamentoExistente: true);
        using var response = await scenario.ProcessarAsync();
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await ValidarMensagemAsync(response, "Pagamento já processado para este agendamento.");
        Assert.Empty(scenario.Gateway.Requests);
        await scenario.ValidarPagamentoExistenteAsync();
    }

    [Fact]
    public async Task Processar_DevePreservar404_QuandoReservaNaoExistir()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ProcessarAsync(id: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await ValidarMensagemAsync(response, "Agendamento não encontrado.");
        await scenario.ValidarSemPagamentoAsync();
    }

    [Fact]
    public async Task Processar_DevePreservar403_QuandoReservaForDeTerceiro()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ProcessarAsync(id: scenario.ReservaDeTerceiro.Id);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        await scenario.ValidarSemPagamentoAsync();
    }

    [Fact]
    public async Task Processar_DevePreservar401_QuandoJwtEstiverAusente()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ProcessarAsync(autenticado: false);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        await scenario.ValidarSemPagamentoAsync();
    }

    private static async Task ValidarMensagemAsync(HttpResponseMessage response, string mensagem)
    {
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "mensagem" }, json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(mensagem, json.RootElement.GetProperty("mensagem").GetString());
    }

    private sealed class Cenario : IDisposable
    {
        private readonly WebApplicationFactory<BarberApp.API.Controllers.ServicosController> _factory;
        private readonly HttpClient _client;
        private ReservaPersistida[] _antes = [];
        private PagamentoPersistido? _pagamentoAnterior;
        public Cliente Cliente { get; } = new("Cliente de teste", "cliente@example.test", "11999990000");
        public Agendamento Reserva { get; private set; } = null!;
        public Agendamento ReservaDeTerceiro { get; private set; } = null!;
        public GatewayFicticio Gateway { get; }
        public CapturadorLogs Logs { get; } = new();

        public Cenario(string ambiente = "Testing", string falha = "nenhuma", bool resultadoAprovado = true)
        {
            Gateway = new GatewayFicticio(falha, resultadoAprovado);
            var database = $"PagamentoErrorPrivacy-{Guid.NewGuid()}";
            _factory = new BarberAppApiFactory(ambiente).WithWebHostBuilder(builder =>
            {
                builder.UseSetting("BootstrapAdmin:Enabled", "false");
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?>
                    {
                        ["BootstrapAdmin:Enabled"] = "false",
                        ["Logging:LogLevel:Default"] = "Information"
                    }));
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<AppDbContext>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));
                    services.RemoveAll<IPaymentService>();
                    services.AddSingleton<IPaymentService>(Gateway);
                    services.RemoveAll<IPagamentoRepository>();
                    services.AddScoped<IPagamentoRepository>(provider => new RepositorioComFalha(
                        new PagamentoRepository(provider.GetRequiredService<AppDbContext>()), falha));
                    services.RemoveAll<IHttpClientFactory>();
                    services.AddSingleton<IHttpClientFactory>(new ProvedorHttpProibido());
                    services.AddSingleton<ILoggerProvider>(Logs);
                });
            });
            _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            _factory.Services.GetRequiredService<ILoggerFactory>()
                .CreateLogger("BarberApp.Tests.Controle").LogWarning("{Controle}", ControleLogger);
        }

        public void ValidarControleLogger() =>
            Assert.Contains(Logs.Entradas, entrada => entrada.Contains(ControleLogger, StringComparison.Ordinal));

        public async Task PrepararAsync(bool pagamentoExistente = false)
        {
            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var outroCliente = new Cliente("Outro cliente", "outro-cliente@example.test", "11999990001");
            var barbeiro = new Barbeiro("Barbeiro de teste", "11999990002", null);
            var servico = new Servico("Serviço de teste", 80m, 30);
            var data = new DateTime(2030, 6, 10, 13, 0, 0, DateTimeKind.Utc);
            Reserva = new Agendamento(Cliente.Id, barbeiro.Id, servico.Id, data, 40m, 30, "Reserva de teste");
            ReservaDeTerceiro = new Agendamento(outroCliente.Id, barbeiro.Id, servico.Id,
                data.AddHours(1), 50m, 30, "Reserva de terceiro de teste");
            context.AddRange(Cliente, outroCliente, barbeiro, servico, Reserva, ReservaDeTerceiro);
            if (pagamentoExistente)
            {
                var payment = new Pagamento(Reserva.Id, 40m);
                payment.Aprovar("MOCK-ONLY-FOR-TESTS-EXISTING", "Mock");
                context.Pagamentos.Add(payment);
                _pagamentoAnterior = Capturar(payment);
            }
            await context.SaveChangesAsync();
            _antes = await CapturarReservasAsync(context);
        }

        public async Task<HttpResponseMessage> ProcessarAsync(Guid? id = null, bool autenticado = true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/pagamentos/{id ?? Reserva.Id}");
            request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
            if (autenticado)
            {
                var claims = new[]
                {
                    new Claim(ClaimTypes.Email, Cliente.Email),
                    new Claim(ClaimTypes.NameIdentifier, "ONLY-FOR-TESTS-USER-ID"),
                    new Claim(ClaimTypes.Role, "Cliente")
                };
                var token = new JwtSecurityToken(issuer: "BarberApp.IntegrationTests", audience: "BarberApp.IntegrationTests",
                    claims: claims, expires: DateTime.UtcNow.AddMinutes(5),
                    signingCredentials: new SigningCredentials(new SymmetricSecurityKey(
                        Encoding.UTF8.GetBytes("integration-tests-secret-key-with-at-least-32-characters")), SecurityAlgorithms.HmacSha256));
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
            }
            try
            {
                return await _client.SendAsync(request);
            }
            finally
            {
                using var scope = _factory.Services.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                Assert.Equal(_antes, await CapturarReservasAsync(context));
            }
        }

        public async Task ValidarResultadoAsync(HttpResponseMessage response, bool aprovado)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var body = json.RootElement;
            Assert.Equal(new[] { "gateway", "gatewayTransacaoId", "id", "status", "valor" },
                body.EnumerateObject().Select(p => p.Name).OrderBy(name => name));
            Assert.Equal(40m, body.GetProperty("valor").GetDecimal());
            Assert.Equal(aprovado ? "Aprovado" : "Recusado", body.GetProperty("status").GetString());
            var sent = Assert.Single(Gateway.Requests);
            Assert.Equal(Reserva.Id, sent.AgendamentoId);
            Assert.Equal(40m, sent.Valor);
            Assert.Equal(Cliente.Email, sent.EmailCliente);
            using var scope = _factory.Services.CreateScope();
            var saved = Assert.Single(await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .Pagamentos.AsNoTracking().ToListAsync());
            Assert.Equal(body.GetProperty("id").GetGuid(), saved.Id);
            Assert.Equal(Reserva.Id, saved.AgendamentoId);
            Assert.Equal(40m, saved.Valor);
            Assert.Equal(aprovado ? StatusPagemento.Aprovado : StatusPagemento.Recusado, saved.Status);
            if (aprovado)
            {
                Assert.Equal("Mock", body.GetProperty("gateway").GetString());
                Assert.Equal("MOCK-ONLY-FOR-TESTS-RESULT", body.GetProperty("gatewayTransacaoId").GetString());
                Assert.Equal("Mock", saved.Gateway);
                Assert.Equal("MOCK-ONLY-FOR-TESTS-RESULT", saved.GatewayTransacaoId);
            }
            else
            {
                Assert.Equal(JsonValueKind.Null, body.GetProperty("gateway").ValueKind);
                Assert.Equal(JsonValueKind.Null, body.GetProperty("gatewayTransacaoId").ValueKind);
                Assert.Null(saved.Gateway);
                Assert.Null(saved.GatewayTransacaoId);
            }
        }

        public async Task ValidarPagamentoExistenteAsync()
        {
            Assert.NotNull(_pagamentoAnterior);
            using var scope = _factory.Services.CreateScope();
            var payment = Assert.Single(await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .Pagamentos.AsNoTracking().ToListAsync());
            Assert.Equal(_pagamentoAnterior, Capturar(payment));
        }

        public async Task ValidarSemPagamentoAsync()
        {
            Assert.Empty(Gateway.Requests);
            using var scope = _factory.Services.CreateScope();
            Assert.Empty(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Pagamentos.AsNoTracking().ToListAsync());
        }

        private static PagamentoPersistido Capturar(Pagamento payment) => new(payment.Id, payment.AgendamentoId,
            payment.Valor, payment.Status, payment.Gateway, payment.GatewayTransacaoId, payment.CridoEm, payment.AtualizadoEm);

        private static async Task<ReservaPersistida[]> CapturarReservasAsync(AppDbContext context)
        {
            var rows = await context.Agendamentos.AsNoTracking().OrderBy(a => a.Id).ToListAsync();
            return rows.Select(a => new ReservaPersistida(a.Id, a.ClienteId, a.BarbeiroId, a.ServicoId, a.DataHora,
                a.Status, a.Observacao, a.PrecoAgendado, a.DuracaoAgendadaMinutos, a.CridoEm, a.AtualizadoEm)).ToArray();
        }

        public void Dispose()
        {
            _client.Dispose();
            _factory.Dispose();
        }

        private sealed record PagamentoPersistido(Guid Id, Guid AgendamentoId, decimal Valor, StatusPagemento Status,
            string? Gateway, string? GatewayTransacaoId, DateTime CriadoEm, DateTime? AtualizadoEm);
        private sealed record ReservaPersistida(Guid Id, Guid ClienteId, Guid BarbeiroId, Guid ServicoId,
            DateTime DataHora, StatusAgendamento Status, string? Observacao, decimal? PrecoAgendado,
            int? DuracaoAgendadaMinutos, DateTime CriadoEm, DateTime? AtualizadoEm);
    }

    private sealed class GatewayFicticio(string falha, bool aprovado) : IPaymentService
    {
        public List<PaymentRequest> Requests { get; } = [];

        public Task<PaymentResult> ProcessarPagamentoAsync(PaymentRequest request)
        {
            Requests.Add(request);
            if (falha == "gateway")
                throw new InvalidOperationException(DiagnosticoFicticio, new Exception(CausaFicticia));
            return Task.FromResult(new PaymentResult(aprovado, aprovado ? "MOCK-ONLY-FOR-TESTS-RESULT" : null,
                aprovado ? null : "ONLY-FOR-TESTS-EXPECTED-DECLINE"));
        }

        public Task<PaymentResult> ReembolsarAsync(string transacaoId) =>
            throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REFUND-ALLOWED");
    }

    private sealed class RepositorioComFalha(IPagamentoRepository real, string falha) : IPagamentoRepository
    {
        public Task<Pagamento?> ObterPorAgendamentoAsync(Guid agendamentoId)
        {
            FalharEm("consulta");
            return real.ObterPorAgendamentoAsync(agendamentoId);
        }

        public Task AdicionarAsync(Pagamento pagamento)
        {
            FalharEm("inclusao");
            return real.AdicionarAsync(pagamento);
        }

        public Task AtualizarAsync(Pagamento pagamento)
        {
            FalharEm("atualizacao");
            return real.AtualizarAsync(pagamento);
        }

        private void FalharEm(string etapa)
        {
            if (falha == etapa)
            {
                // A mesma frase de negócio em uma falha técnica não transforma sua causa em pagamento duplicado.
                var mensagem = etapa == "consulta"
                    ? "Pagamento já processado para este agendamento."
                    : DiagnosticoFicticio;
                throw new DbUpdateException(mensagem, new InvalidOperationException($"{DiagnosticoFicticio}: {CausaFicticia}"));
            }
        }
    }

    private sealed class CapturadorLogs : ILoggerProvider
    {
        public ConcurrentQueue<string> Entradas { get; } = new();
        public ILogger CreateLogger(string categoryName) => new LoggerCapturado(Entradas);
        public void Dispose() { }

        private sealed class LoggerCapturado(ConcurrentQueue<string> entradas) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var valores = state is IEnumerable<KeyValuePair<string, object?>> estrutura
                    ? string.Join(" | ", estrutura.Select(item => $"{item.Key}={item.Value}"))
                    : state?.ToString();
                entradas.Enqueue($"{formatter(state, exception)} | {valores} | {exception}");
            }
        }
    }

    private sealed class ProvedorHttpProibido : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
    }
}
