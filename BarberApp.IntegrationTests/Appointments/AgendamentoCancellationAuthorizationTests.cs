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

public sealed class AgendamentoCancellationAuthorizationTests
{
    [Theory]
    [InlineData("Admin", false)]
    [InlineData("Admin", true)]
    [InlineData("Cliente", false)]
    [InlineData("Cliente", true)]
    [InlineData("Barbeiro", false)]
    [InlineData("Barbeiro", true)]
    public async Task Cancelar_DeveRetornar204EPreservarPreco_QuandoUsuarioTiverPermissao(string role, bool confirmed)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync(confirmed);
        // Admin e Cliente não dependem de vínculo de barbeiro; Barbeiro deve ter o vínculo correto.
        var barberClaim = role == "Barbeiro" ? scenario.Barbeiro.Id.ToString() : scenario.OutroBarbeiro.Id.ToString();
        using var response = await scenario.CancelarAsync(role, barberClaim);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync());
        await scenario.ValidarEstadoAsync(StatusAgendamento.Cancelado, updated: true);
    }

    [Theory]
    [InlineData("outro-barbeiro")]
    [InlineData("sem-vinculo")]
    [InlineData("vinculo-invalido")]
    [InlineData("vinculo-vazio")]
    public async Task Cancelar_DeveRetornar403SemAlterarReserva_QuandoBarbeiroNaoEstiverVinculado(string identity)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        var barberClaim = identity switch
        {
            "outro-barbeiro" => scenario.OutroBarbeiro.Id.ToString(),
            "vinculo-invalido" => "ONLY-FOR-TESTS-NOT-A-GUID",
            "vinculo-vazio" => Guid.Empty.ToString(),
            _ => null
        };
        using var response = await scenario.CancelarAsync("Barbeiro", barberClaim);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await scenario.ValidarEstadoAsync(StatusAgendamento.Pendente);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("PapelDesconhecido")]
    public async Task Cancelar_DeveRetornar403SemAlterarReserva_QuandoJwtNaoTiverRolePermitida(string? role)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        // Conhecer o ID correto do barbeiro não substitui ter uma role autorizada.
        using var response = await scenario.CancelarAsync(role, scenario.Barbeiro.Id.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await scenario.ValidarEstadoAsync(StatusAgendamento.Pendente);
    }

    [Theory]
    [InlineData("outro-cliente@example.test")]
    [InlineData("sem-perfil@example.test")]
    public async Task Cancelar_DevePreservarRestricaoDoCliente_QuandoReservaNaoForDele(string email)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.CancelarAsync("Cliente", scenario.Barbeiro.Id.ToString(), email: email);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        await scenario.ValidarEstadoAsync(StatusAgendamento.Pendente);
    }

    [Theory]
    [InlineData("sem-chave", 401)]
    [InlineData("chave-invalida", 403)]
    [InlineData("sem-jwt", 401)]
    public async Task Cancelar_DevePreservarBarreirasDeAutenticacao_SemAlterarReserva(string identity, int status)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.CancelarAsync("Admin", identity: identity);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        await scenario.ValidarEstadoAsync(StatusAgendamento.Pendente);
    }

    [Fact]
    public async Task Cancelar_DevePreservar404_QuandoAdminConsultarReservaInexistente()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync();
        using var response = await scenario.CancelarAsync("Admin", id: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Agendamento não encontrado.", json.RootElement.GetProperty("mensagem").GetString());
        await scenario.ValidarEstadoAsync(StatusAgendamento.Pendente);
    }

    [Fact]
    public async Task Cancelar_DevePreservarRegraDeEstado_QuandoReservaEstiverConcluida()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync(confirmed: true, completed: true);
        using var response = await scenario.CancelarAsync("Admin");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await scenario.ValidarEstadoAsync(StatusAgendamento.Concluido);
    }

    private sealed class Cenario : IDisposable
    {
        public WebApplicationFactory<BarberApp.API.Controllers.ServicosController> Factory { get; }
        public HttpClient Client { get; }
        public Cliente Cliente { get; } = new("Cliente de teste", "cliente@example.test", "11999990000");
        public Cliente OutroCliente { get; } = new("Outro cliente", "outro-cliente@example.test", "11999990001");
        public Barbeiro Barbeiro { get; } = new("Barbeiro de teste", "11999990002", null);
        public Barbeiro OutroBarbeiro { get; } = new("Outro barbeiro", "11999990003", null);
        public Agendamento Reserva { get; private set; } = null!;
        private DateTime? _updatedBefore;

        public Cenario()
        {
            var database = $"CancellationAuthorization-{Guid.NewGuid()}";
            Factory = new BarberAppApiFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<AppDbContext>();
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));
                services.RemoveAll<IHttpClientFactory>();
                services.AddSingleton<IHttpClientFactory>(new ProvedorProibido());
            }));
            Client = Factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        }

        public async Task PrepararAsync(bool confirmed = false, bool completed = false)
        {
            using var scope = Factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var service = new Servico("Corte de teste", 40m, 30);
            context.AddRange(Cliente, OutroCliente, Barbeiro, OutroBarbeiro, service);
            Reserva = new Agendamento(Cliente.Id, Barbeiro.Id, service.Id,
                DateTime.UtcNow.Date.AddDays(14).AddHours(13), 40m);
            if (confirmed) Reserva.Confirmar();
            if (completed) Reserva.Concluir();
            _updatedBefore = Reserva.AtualizadoEm;
            context.Agendamentos.Add(Reserva);
            await context.SaveChangesAsync();
        }

        public async Task<HttpResponseMessage> CancelarAsync(string? role, string? barberClaim = null,
            string? email = null, string identity = "valida", Guid? id = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Patch, $"/api/agendamentos/{id ?? Reserva.Id}/cancelar");
            if (identity != "sem-chave") request.Headers.Add("X-API-Key",
                identity == "chave-invalida" ? "ONLY-FOR-TESTS-WRONG-KEY" : BarberAppApiFactory.ApiKey);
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
            return await Client.SendAsync(request);
        }

        public async Task ValidarEstadoAsync(StatusAgendamento status, bool updated = false)
        {
            using var scope = Factory.Services.CreateScope();
            var saved = Assert.Single(await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .Agendamentos.AsNoTracking().ToListAsync());
            Assert.Equal(Reserva.Id, saved.Id);
            Assert.Equal(status, saved.Status);
            Assert.Equal(40m, saved.PrecoAgendado);
            Assert.Equal(Cliente.Id, saved.ClienteId);
            Assert.Equal(Barbeiro.Id, saved.BarbeiroId);
            Assert.Equal(Reserva.ServicoId, saved.ServicoId);
            Assert.Equal(Reserva.DataHora, saved.DataHora);
            if (updated)
                Assert.NotNull(saved.AtualizadoEm);
            else
                Assert.Equal(_updatedBefore, saved.AtualizadoEm);
        }

        public void Dispose()
        {
            Client.Dispose();
            Factory.Dispose();
        }

        private sealed class ProvedorProibido : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) =>
                throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
        }
    }
}
