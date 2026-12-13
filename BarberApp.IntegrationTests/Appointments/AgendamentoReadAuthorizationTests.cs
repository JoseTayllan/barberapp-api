using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BarberApp.Domain.Entities;
using BarberApp.Domain.Enums;
using BarberApp.Infrastructure.Data;
using BarberApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BarberApp.IntegrationTests.Appointments;

public sealed class AgendamentoReadAuthorizationTests
{
    [Theory]
    [InlineData("Admin")]
    [InlineData("Cliente")]
    [InlineData("Barbeiro")]
    public async Task Listar_DeveRetornarSomenteReservasPermitidas_QuandoRoleForConhecida(string role)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ConsultarAsync(true, role, scenario.Barbeiro.Id.ToString());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await scenario.ValidarListaAsync(response, role);
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Cliente")]
    [InlineData("Barbeiro")]
    public async Task ObterPorId_DevePreservarContrato_QuandoUsuarioPuderVerReserva(string role)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ConsultarAsync(false, role, scenario.Barbeiro.Id.ToString());
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        scenario.ValidarReserva(json.RootElement, scenario.Reserva);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Consultar_DeveAceitarGuidEquivalenteEmMaiusculas_QuandoBarbeiroEstiverVinculado(bool listar)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var barberClaim = scenario.Barbeiro.Id.ToString().ToUpperInvariant();
        // O ID fixo contém letras: o teste realmente cobre representações textuais diferentes.
        Assert.NotEqual(scenario.Barbeiro.Id.ToString(), barberClaim);
        using var response = await scenario.ConsultarAsync(listar, "Barbeiro", barberClaim);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        if (listar)
            await scenario.ValidarListaAsync(response, "Barbeiro");
        else
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            scenario.ValidarReserva(json.RootElement, scenario.Reserva);
        }
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(true, "PapelDesconhecido")]
    [InlineData(false, "PapelDesconhecido")]
    public async Task Consultar_DeveRetornar403_QuandoJwtNaoTiverRolePermitida(bool listar, string? role)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        // Email de Cliente e vínculo correto não substituem uma role autorizada.
        using var response = await scenario.ConsultarAsync(listar, role, scenario.Barbeiro.Id.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData(true, "ausente", 400)]
    [InlineData(false, "ausente", 403)]
    [InlineData(true, "malformado", 403)]
    [InlineData(false, "malformado", 403)]
    [InlineData(true, "vazio", 403)]
    [InlineData(false, "vazio", 403)]
    public async Task Consultar_DeveRecusarVinculoInvalidoSemExporReserva(bool listar, string identity, int status)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var barberClaim = identity switch
        {
            "malformado" => "ONLY-FOR-TESTS-NOT-A-GUID",
            "vazio" => Guid.Empty.ToString(),
            _ => null
        };
        using var response = await scenario.ConsultarAsync(listar, "Barbeiro", barberClaim);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        if (status == 400)
            await ValidarMensagemAsync(response, "Barbeiro não vinculado ao usuário.");
        else
            Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData("Cliente")]
    [InlineData("Barbeiro")]
    public async Task ObterPorId_DeveRetornar403_QuandoReservaForDeTerceiros(string role)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ConsultarAsync(false, role, scenario.Barbeiro.Id.ToString(),
            id: scenario.ReservaDeTerceiros.Id);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
    }

    [Theory]
    [InlineData(true, "sem-chave", 401)]
    [InlineData(false, "sem-chave", 401)]
    [InlineData(true, "chave-invalida", 403)]
    [InlineData(false, "chave-invalida", 403)]
    [InlineData(true, "sem-jwt", 401)]
    [InlineData(false, "sem-jwt", 401)]
    public async Task Consultar_DevePreservarBarreirasDeAutenticacao(bool listar, string identity, int status)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ConsultarAsync(listar, "Admin", identity: identity);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
    }

    [Fact]
    public async Task ObterPorId_DevePreservar404_QuandoAdminConsultarReservaInexistente()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ConsultarAsync(false, "Admin", id: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await ValidarMensagemAsync(response, "Agendamento não encontrado.");
    }

    [Theory]
    [InlineData(true, 404)]
    [InlineData(false, 403)]
    public async Task Consultar_DevePreservarRecusa_QuandoClienteNaoTiverPerfil(bool listar, int status)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.ConsultarAsync(listar, "Cliente", email: "sem-perfil@example.test");
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        if (listar)
            await ValidarMensagemAsync(response, "Perfil de cliente não encontrado.");
        else
            Assert.Empty(await response.Content.ReadAsByteArrayAsync());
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
        private ReservaPersistida[] _before = [];
        public Cliente Cliente { get; } = new("Cliente de teste", "cliente@example.test", "11999990000");
        private Cliente OutroCliente { get; } = new("Outro cliente", "outro-cliente@example.test", "11999990001");
        public Barbeiro Barbeiro { get; } = new("Barbeiro de teste", "11999990002", null);
        private Barbeiro OutroBarbeiro { get; } = new("Outro barbeiro", "11999990003", null);
        private Servico Servico { get; } = new("Corte de teste", 80m, 30);
        public Agendamento Reserva { get; private set; } = null!;
        public Agendamento ReservaDeTerceiros { get; private set; } = null!;
        private Agendamento OutraReservaDoBarbeiro { get; set; } = null!;

        public Cenario()
        {
            var database = $"ReadAuthorization-{Guid.NewGuid()}";
            _factory = new BarberAppApiFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<AppDbContext>();
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new ProvedorProibido());
            }));
            _client = _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        }

        public async Task PrepararAsync()
        {
            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Entry(Barbeiro).Property(b => b.Id).CurrentValue = Guid.Parse("abcdefab-abcd-abcd-abcd-abcdefabcdef");
            context.Entry(OutroBarbeiro).Property(b => b.Id).CurrentValue = Guid.Parse("fedcbafe-dcba-dcba-dcba-fedcbafedcba");
            context.AddRange(Cliente, OutroCliente, Barbeiro, OutroBarbeiro, Servico);
            var data = new DateTime(2030, 6, 10, 13, 0, 0, DateTimeKind.Utc);
            Reserva = new Agendamento(Cliente.Id, Barbeiro.Id, Servico.Id, data, 40m, 30, "Reserva de teste");
            ReservaDeTerceiros = new Agendamento(OutroCliente.Id, OutroBarbeiro.Id, Servico.Id,
                data.AddHours(1), 45m, 30, "Outra reserva de teste");
            OutraReservaDoBarbeiro = new Agendamento(OutroCliente.Id, Barbeiro.Id, Servico.Id,
                data.AddHours(2), 50m, 30, "Terceira reserva de teste");
            ReservaDeTerceiros.Confirmar();
            context.Agendamentos.AddRange(Reserva, ReservaDeTerceiros, OutraReservaDoBarbeiro);
            await context.SaveChangesAsync();
            _before = await CapturarAsync(context);
        }

        public async Task<HttpResponseMessage> ConsultarAsync(bool listar, string? role, string? barberClaim = null,
            string? email = null, string identity = "valida", Guid? id = null)
        {
            var route = listar ? "/api/agendamentos" : $"/api/agendamentos/{id ?? Reserva.Id}";
            using var request = new HttpRequestMessage(HttpMethod.Get, route);
            if (identity != "sem-chave")
                request.Headers.Add("X-API-Key", identity == "chave-invalida"
                    ? "ONLY-FOR-TESTS-WRONG-KEY" : BarberAppApiFactory.ApiKey);
            if (identity != "sem-jwt")
            {
                var claims = new List<Claim>
                {
                    new(ClaimTypes.Email, email ?? Cliente.Email),
                    new(ClaimTypes.NameIdentifier, "ONLY-FOR-TESTS-USER-ID")
                };
                if (role is not null) claims.Add(new Claim(ClaimTypes.Role, role));
                if (barberClaim is not null) claims.Add(new Claim("BarbeiroId", barberClaim));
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
                // Executa antes das asserções HTTP, inclusive no RED e em exception do endpoint.
                await ValidarSemAlteracoesAsync();
            }
        }

        public async Task ValidarListaAsync(HttpResponseMessage response, string role)
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(JsonValueKind.Array, json.RootElement.ValueKind);
            var expected = role switch
            {
                "Admin" => new[] { Reserva, ReservaDeTerceiros, OutraReservaDoBarbeiro },
                "Barbeiro" => new[] { Reserva, OutraReservaDoBarbeiro },
                _ => new[] { Reserva }
            };
            var actual = json.RootElement.EnumerateArray().ToArray();
            Assert.Equal(expected.Select(a => a.Id).OrderBy(id => id),
                actual.Select(a => a.GetProperty("id").GetGuid()).OrderBy(id => id));
            foreach (var item in actual)
                ValidarReserva(item, Assert.Single(expected, a => a.Id == item.GetProperty("id").GetGuid()));
        }

        public void ValidarReserva(JsonElement item, Agendamento expected)
        {
            var fields = new[] { "id", "nomeCliente", "nomeBarbeiro", "nomeServico", "precoServico", "dataHora", "status", "precoAgendado" };
            Assert.Equal(fields.OrderBy(name => name), item.EnumerateObject().Select(p => p.Name).OrderBy(name => name));
            Assert.Equal(expected.Id, item.GetProperty("id").GetGuid());
            Assert.Equal(expected.ClienteId == Cliente.Id ? Cliente.Nome : OutroCliente.Nome,
                item.GetProperty("nomeCliente").GetString());
            Assert.Equal(expected.BarbeiroId == Barbeiro.Id ? Barbeiro.Nome : OutroBarbeiro.Nome,
                item.GetProperty("nomeBarbeiro").GetString());
            Assert.Equal(Servico.Nome, item.GetProperty("nomeServico").GetString());
            Assert.Equal(80m, item.GetProperty("precoServico").GetDecimal());
            Assert.Equal(expected.PrecoAgendado, item.GetProperty("precoAgendado").GetDecimal());
            Assert.Equal(expected.DataHora, item.GetProperty("dataHora").GetDateTime());
            Assert.Equal(expected.Status.ToString(), item.GetProperty("status").GetString());
        }

        private async Task ValidarSemAlteracoesAsync()
        {
            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            Assert.Equal(_before, await CapturarAsync(context));
        }

        private static async Task<ReservaPersistida[]> CapturarAsync(AppDbContext context)
        {
            var reservas = await context.Agendamentos.AsNoTracking().OrderBy(a => a.Id).ToListAsync();
            return reservas.Select(a => new ReservaPersistida(a.Id, a.ClienteId, a.BarbeiroId, a.ServicoId,
                a.DataHora, a.Status, a.Observacao, a.PrecoAgendado, a.DuracaoAgendadaMinutos,
                a.CridoEm, a.AtualizadoEm)).ToArray();
        }

        public void Dispose()
        {
            _client.Dispose();
            _factory.Dispose();
        }

        private sealed record ReservaPersistida(Guid Id, Guid ClienteId, Guid BarbeiroId, Guid ServicoId,
            DateTime DataHora, StatusAgendamento Status, string? Observacao, decimal? PrecoAgendado,
            int? DuracaoAgendadaMinutos, DateTime CriadoEm, DateTime? AtualizadoEm);

        private sealed class ProvedorProibido : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) =>
                throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
        }
    }
}
