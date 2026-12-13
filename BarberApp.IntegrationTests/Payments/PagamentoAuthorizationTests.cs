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
using BarberApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BarberApp.IntegrationTests.Payments;

public sealed class PagamentoAuthorizationTests
{
    [Theory]
    [InlineData(false, 40)]
    [InlineData(true, 80)]
    public async Task Processar_DevePreservarContratoEValor_QuandoClientePagarPropriaReserva(bool legado, int valor)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync(legado);
        using var response = await scenario.ProcessarAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var body = json.RootElement;
        Assert.Equal(new[] { "gateway", "gatewayTransacaoId", "id", "status", "valor" },
            body.EnumerateObject().Select(p => p.Name).OrderBy(name => name));
        Assert.Equal(valor, body.GetProperty("valor").GetDecimal());
        Assert.Equal("Aprovado", body.GetProperty("status").GetString());
        Assert.Equal("Mock", body.GetProperty("gateway").GetString());
        Assert.Equal("MOCK-ONLY-FOR-TESTS-TRANSACTION", body.GetProperty("gatewayTransacaoId").GetString());
        var request = Assert.Single(scenario.Provider.Requests);
        Assert.Equal(scenario.Reserva.Id, request.AgendamentoId);
        Assert.Equal(valor, request.Valor);
        Assert.Equal(scenario.Cliente.Email, request.EmailCliente);
        Assert.Equal("Serviço de teste", request.DescricaoServico);
        await scenario.ValidarPagamentoAsync(body.GetProperty("id").GetGuid(), valor);
    }

    [Fact]
    public async Task Processar_DeveRetornar403SemEfeitos_QuandoReservaForDeOutroCliente()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ProcessarAsync(id: scenario.ReservaDeTerceiros.Id);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        await scenario.ValidarSemPagamentoAsync();
    }

    [Theory]
    [InlineData("sem-perfil")]
    [InlineData("sem-email")]
    public async Task Processar_DeveRetornar403SemEfeitos_QuandoClienteNaoPuderSerIdentificado(string identity)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ProcessarAsync(email: "sem-perfil@example.test",
            incluirEmail: identity != "sem-email");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        await scenario.ValidarSemPagamentoAsync();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("PapelDesconhecido")]
    [InlineData("Admin")]
    [InlineData("Barbeiro")]
    public async Task Processar_DeveRetornar403SemEfeitos_QuandoRoleNaoForCliente(string? role)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        // Email conhecido e vínculo de Barbeiro não autorizam iniciar pagamento de terceiros.
        using var response = await scenario.ProcessarAsync(role: role, id: scenario.ReservaDeTerceiros.Id);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        await scenario.ValidarSemPagamentoAsync();
    }

    [Fact]
    public async Task Processar_DevePreservar404SemEfeitos_QuandoReservaNaoExistir()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ProcessarAsync(id: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "mensagem" }, json.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Agendamento não encontrado.", json.RootElement.GetProperty("mensagem").GetString());
        await scenario.ValidarSemPagamentoAsync();
    }

    [Theory]
    [InlineData("sem-chave", 401)]
    [InlineData("chave-invalida", 403)]
    [InlineData("sem-jwt", 401)]
    public async Task Processar_DevePreservarAutenticacaoSemEfeitos(string identity, int status)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ProcessarAsync(identity: identity);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        await scenario.ValidarSemPagamentoAsync();
    }

    private sealed class Cenario : IDisposable
    {
        private readonly WebApplicationFactory<BarberApp.API.Controllers.ServicosController> _factory;
        private readonly HttpClient _client;
        private ReservaPersistida[] _before = [];
        public Cliente Cliente { get; } = new("Cliente de teste", "cliente@example.test", "11999990000");
        public Agendamento Reserva { get; private set; } = null!;
        public Agendamento ReservaDeTerceiros { get; private set; } = null!;
        public ProvedorObservado Provider { get; } = new();

        public Cenario()
        {
            var database = $"PagamentoAuthorization-{Guid.NewGuid()}";
            _factory = new BarberAppApiFactory().WithWebHostBuilder(builder =>
            {
                builder.UseSetting("BootstrapAdmin:Enabled", "false");
                builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                    new Dictionary<string, string?> { ["BootstrapAdmin:Enabled"] = "false" }));
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<AppDbContext>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));
                    services.RemoveAll<IPaymentService>();
                    services.AddSingleton<IPaymentService>(Provider);
                    services.RemoveAll<IHttpClientFactory>();
                    services.AddSingleton<IHttpClientFactory>(new ProvedorHttpProibido());
                });
            });
            _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        }

        public async Task PrepararAsync(bool legado = false)
        {
            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var outroCliente = new Cliente("Outro cliente", "outro-cliente@example.test", "11999990001");
            var barbeiro = new Barbeiro("Barbeiro de teste", "11999990002", null);
            var servico = new Servico("Serviço de teste", 80m, 30);
            var data = new DateTime(2030, 6, 10, 13, 0, 0, DateTimeKind.Utc);
            Reserva = legado
                ? new Agendamento(Cliente.Id, barbeiro.Id, servico.Id, data, "Reserva legada de teste")
                : new Agendamento(Cliente.Id, barbeiro.Id, servico.Id, data, 40m, 30, "Reserva de teste");
            ReservaDeTerceiros = new Agendamento(outroCliente.Id, barbeiro.Id, servico.Id,
                data.AddHours(1), 50m, 30, "Reserva de terceiro de teste");
            context.AddRange(Cliente, outroCliente, barbeiro, servico, Reserva, ReservaDeTerceiros);
            await context.SaveChangesAsync();
            _before = await CapturarAsync(context);
        }

        public async Task<HttpResponseMessage> ProcessarAsync(string? role = "Cliente", string? email = null,
            string identity = "valida", Guid? id = null, bool incluirEmail = true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/pagamentos/{id ?? Reserva.Id}");
            if (identity != "sem-chave")
                request.Headers.Add("X-API-Key", identity == "chave-invalida"
                    ? "ONLY-FOR-TESTS-WRONG-KEY" : BarberAppApiFactory.ApiKey);
            if (identity != "sem-jwt")
            {
                var claims = new List<Claim>
                {
                    new(ClaimTypes.NameIdentifier, "ONLY-FOR-TESTS-USER-ID")
                };
                if (incluirEmail) claims.Add(new Claim(ClaimTypes.Email, email ?? Cliente.Email));
                if (role is not null) claims.Add(new Claim(ClaimTypes.Role, role));
                if (role == "Barbeiro") claims.Add(new Claim("BarbeiroId", ReservaDeTerceiros.BarbeiroId.ToString()));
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
                Assert.Equal(_before, await CapturarAsync(context));
            }
        }

        public async Task ValidarSemPagamentoAsync()
        {
            Assert.Empty(Provider.Requests);
            using var scope = _factory.Services.CreateScope();
            Assert.Empty(await scope.ServiceProvider.GetRequiredService<AppDbContext>().Pagamentos.AsNoTracking().ToListAsync());
        }

        public async Task ValidarPagamentoAsync(Guid id, decimal valor)
        {
            using var scope = _factory.Services.CreateScope();
            var payment = Assert.Single(await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .Pagamentos.AsNoTracking().ToListAsync());
            Assert.Equal(id, payment.Id);
            Assert.Equal(Reserva.Id, payment.AgendamentoId);
            Assert.Equal(valor, payment.Valor);
            Assert.Equal(StatusPagemento.Aprovado, payment.Status);
            Assert.Equal("Mock", payment.Gateway);
            Assert.Equal("MOCK-ONLY-FOR-TESTS-TRANSACTION", payment.GatewayTransacaoId);
        }

        private static async Task<ReservaPersistida[]> CapturarAsync(AppDbContext context)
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

        private sealed record ReservaPersistida(Guid Id, Guid ClienteId, Guid BarbeiroId, Guid ServicoId,
            DateTime DataHora, StatusAgendamento Status, string? Observacao, decimal? PrecoAgendado,
            int? DuracaoAgendadaMinutos, DateTime CriadoEm, DateTime? AtualizadoEm);

        public sealed class ProvedorObservado : IPaymentService
        {
            public List<PaymentRequest> Requests { get; } = [];

            public Task<PaymentResult> ProcessarPagamentoAsync(PaymentRequest request)
            {
                Requests.Add(request);
                return Task.FromResult(new PaymentResult(true, "MOCK-ONLY-FOR-TESTS-TRANSACTION", null));
            }

            public Task<PaymentResult> ReembolsarAsync(string transacaoId) =>
                throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REFUND-ALLOWED");
        }

        private sealed class ProvedorHttpProibido : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) =>
                throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
        }
    }
}
