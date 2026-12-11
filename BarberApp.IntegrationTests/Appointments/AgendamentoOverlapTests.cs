using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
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

public sealed class AgendamentoOverlapTests
{
    [Theory]
    [InlineData(120, 30, 600, 630, 400, false)]
    [InlineData(120, 30, 600, 690, 400, false)]
    [InlineData(30, 120, 510, 600, 201, false)]
    [InlineData(30, 120, 600, 630, 201, false)]
    [InlineData(30, 120, 600, 570, 400, false)]
    [InlineData(120, 30, 600, 570, 201, false)]
    [InlineData(120, 30, 600, 571, 400, false)]
    [InlineData(120, 30, 600, 720, 201, false)]
    [InlineData(60, 60, 600, 630, 400, false)]
    [InlineData(60, 60, 600, 660, 201, false)]
    [InlineData(120, 30, 600, 630, 400, true)]
    [InlineData(30, 120, 510, 600, 201, true)]
    public async Task Criar_DeveCompararIntervalosComDuracaoDeCadaServico_SemModificarReservaAnterior(
        int existingDuration, int requestedDuration, int existingStart, int requestedStart, int status, bool confirmed)
    {
        using var scenario = new Cenario(existingDuration, requestedDuration);
        await scenario.PrepararAsync(existingStart, confirmed ? StatusAgendamento.Confirmado : StatusAgendamento.Pendente);
        using var response = await scenario.CriarAsync(requestedStart);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        if (status == 201)
        {
            Assert.NotNull(response.Headers.Location);
            using var created = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.NotEqual(scenario.Reserva.Id, created.RootElement.GetProperty("id").GetGuid());
            Assert.Equal("Pendente", created.RootElement.GetProperty("status").GetString());
            Assert.Equal(50.99m, created.RootElement.GetProperty("precoAgendado").GetDecimal());
            Assert.Equal(scenario.ParaUtc(requestedStart), created.RootElement.GetProperty("dataHora").GetDateTime());
        }
        else
        {
            using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Já existe um agendamento neste horário para este barbeiro.",
                error.RootElement.GetProperty("mensagem").GetString());
        }
        await scenario.ValidarPersistenciaAsync(status == 201 ? 2 : 1, status == 201 ? requestedStart : null);
    }

    [Theory]
    [InlineData(120, 30, 600, "10:30", false, false)]
    [InlineData(120, 30, 600, "11:30", false, false)]
    [InlineData(30, 120, 510, "10:00", true, false)]
    [InlineData(30, 60, 630, "11:00", true, false)]
    [InlineData(120, 30, 600, "09:30", true, false)]
    [InlineData(120, 30, 600, "12:00", true, false)]
    [InlineData(60, 60, 600, "10:00", false, false)]
    [InlineData(60, 60, 600, "11:00", true, false)]
    [InlineData(120, 30, 600, "10:30", false, true)]
    [InlineData(30, 120, 510, "10:00", true, true)]
    public async Task ConsultarHorarios_DeveUsarDuracaoDeCadaReservaSemAlterarContratoOuDados(
        int existingDuration, int requestedDuration, int existingStart, string slot, bool available, bool confirmed)
    {
        using var scenario = new Cenario(existingDuration, requestedDuration);
        await scenario.PrepararAsync(existingStart, confirmed ? StatusAgendamento.Confirmado : StatusAgendamento.Pendente);
        await scenario.ValidarHorarioAsync(slot, available);
        await scenario.ValidarPersistenciaAsync(1);
    }

    [Theory]
    [InlineData(StatusAgendamento.Cancelado)]
    [InlineData(StatusAgendamento.Concluido)]
    public async Task Criar_DeveIgnorarReservaInativa_QuandoHorarioForReutilizado(StatusAgendamento state)
    {
        using var scenario = new Cenario(60, 30);
        await scenario.PrepararAsync(600, state);
        using var response = await scenario.CriarAsync(600);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await scenario.ValidarPersistenciaAsync(2, 600);
    }

    [Theory]
    [InlineData(StatusAgendamento.Cancelado)]
    [InlineData(StatusAgendamento.Concluido)]
    public async Task ConsultarHorarios_DevePreservarHorarioLivre_QuandoReservaEstiverInativa(StatusAgendamento state)
    {
        using var scenario = new Cenario(60, 30);
        await scenario.PrepararAsync(600, state);
        await scenario.ValidarHorarioAsync("10:00", true);
        await scenario.ValidarPersistenciaAsync(1);
    }

    [Fact]
    public async Task CriarEConsultarHorarios_DeveIgnorarReservasDeOutroBarbeiro()
    {
        using var scenario = new Cenario(120, 30);
        await scenario.PrepararAsync(600, StatusAgendamento.Pendente, otherBarber: true);
        await scenario.ValidarHorarioAsync("10:00", true);
        using var response = await scenario.CriarAsync(600);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await scenario.ValidarPersistenciaAsync(2, 600);
    }

    private sealed class Cenario : IDisposable
    {
        public WebApplicationFactory<BarberApp.API.Controllers.ServicosController> Factory { get; }
        public HttpClient Client { get; }
        public Agendamento Reserva { get; private set; } = null!;
        private readonly Cliente _cliente = new("Cliente de teste", "overlap@example.test", "11999990000");
        private readonly Cliente _outroCliente = new("Outro cliente", "outro-overlap@example.test", "11999990003");
        private readonly Barbeiro _barbeiro = new("Barbeiro de teste", "11999990001", null);
        private readonly Barbeiro _outroBarbeiro = new("Outro barbeiro", "11999990002", null);
        private readonly Servico _servicoAnterior;
        private readonly Servico _servicoSolicitado;
        private readonly DateTime _bookingDay;
        private StatusAgendamento _originalState;
        private DateTime? _originalUpdatedAt;

        public Cenario(int existingDuration, int requestedDuration)
        {
            _servicoAnterior = new Servico("Serviço anterior", 40m, existingDuration);
            _servicoSolicitado = new Servico("Serviço solicitado", 50.99m, requestedDuration);
            var future = DateTime.UtcNow.Date.AddDays(14);
            _bookingDay = DateTime.SpecifyKind(future.AddDays(((int)DayOfWeek.Monday - (int)future.DayOfWeek + 7) % 7),
                DateTimeKind.Unspecified);
            var database = $"AgendamentoOverlap-{Guid.NewGuid()}";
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

        public DateTime ParaUtc(int minutes) => TimeZoneInfo.ConvertTimeToUtc(_bookingDay.AddMinutes(minutes),
            TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time"));

        public async Task PrepararAsync(int existingStart, StatusAgendamento state, bool otherBarber = false)
        {
            using var scope = Factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.AddRange(_cliente, _outroCliente, _barbeiro, _outroBarbeiro, _servicoAnterior, _servicoSolicitado);
            context.DisponibilidadesBarbeiros.Add(new DisponibilidadeBarbeiro(_barbeiro.Id, DiaSemana.Segunda,
                TimeSpan.FromHours(8), TimeSpan.FromHours(18)));
            Reserva = new Agendamento(otherBarber ? _outroCliente.Id : _cliente.Id,
                otherBarber ? _outroBarbeiro.Id : _barbeiro.Id,
                _servicoAnterior.Id, ParaUtc(existingStart), 40m);
            if (state is StatusAgendamento.Confirmado or StatusAgendamento.Concluido) Reserva.Confirmar();
            if (state == StatusAgendamento.Concluido) Reserva.Concluir();
            if (state == StatusAgendamento.Cancelado) Reserva.Cancelar();
            _originalState = Reserva.Status;
            _originalUpdatedAt = Reserva.AtualizadoEm;
            context.Agendamentos.Add(Reserva);
            await context.SaveChangesAsync();
        }

        public async Task<HttpResponseMessage> CriarAsync(int start)
        {
            using var request = Request(HttpMethod.Post, "/api/agendamentos", authenticated: true);
            request.Content = JsonContent.Create(new
            {
                barbeiroId = _barbeiro.Id,
                servicoId = _servicoSolicitado.Id,
                dataHora = _bookingDay.AddMinutes(start),
                observacao = "ONLY-FOR-TESTS-OVERLAP"
            });
            return await Client.SendAsync(request);
        }

        public async Task ValidarHorarioAsync(string slot, bool available)
        {
            var date = _bookingDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            using var request = Request(HttpMethod.Get,
                $"/api/agendamentos/horarios-disponiveis?barbeiroId={_barbeiro.Id}&servicoId={_servicoSolicitado.Id}&data={date}",
                authenticated: false);
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.NotEqual(0, json.RootElement.GetArrayLength());
            foreach (var item in json.RootElement.EnumerateArray())
            {
                Assert.Equal(new[] { "disponivel", "horario" },
                    item.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray());
            }
            var row = Assert.Single(json.RootElement.EnumerateArray(), item => item.GetProperty("horario").GetString() == slot);
            Assert.Equal(available, row.GetProperty("disponivel").GetBoolean());
        }

        public async Task ValidarPersistenciaAsync(int count, int? requestedStart = null)
        {
            using var scope = Factory.Services.CreateScope();
            var rows = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Agendamentos.AsNoTracking().ToListAsync();
            Assert.Equal(count, rows.Count);
            var old = Assert.Single(rows, a => a.Id == Reserva.Id);
            Assert.Equal(_originalState, old.Status);
            Assert.Equal(_originalUpdatedAt, old.AtualizadoEm);
            Assert.Equal(40m, old.PrecoAgendado);
            Assert.Equal(Reserva.DataHora, old.DataHora);
            Assert.Equal(Reserva.ClienteId, old.ClienteId);
            Assert.Equal(Reserva.BarbeiroId, old.BarbeiroId);
            Assert.Equal(_servicoAnterior.Id, old.ServicoId);
            if (requestedStart.HasValue)
            {
                var added = Assert.Single(rows, a => a.Id != Reserva.Id);
                Assert.Equal(_barbeiro.Id, added.BarbeiroId);
                Assert.Equal(_cliente.Id, added.ClienteId);
                Assert.Equal(_servicoSolicitado.Id, added.ServicoId);
                Assert.Equal(ParaUtc(requestedStart.Value), added.DataHora);
                Assert.Equal(StatusAgendamento.Pendente, added.Status);
                Assert.Equal(50.99m, added.PrecoAgendado);
            }
        }

        private HttpRequestMessage Request(HttpMethod method, string path, bool authenticated)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
            if (!authenticated) return request;
            var token = new JwtSecurityToken(issuer: "BarberApp.IntegrationTests", audience: "BarberApp.IntegrationTests",
                claims: new[] { new Claim(ClaimTypes.Role, "Cliente"), new Claim(ClaimTypes.Email, _cliente.Email),
                    new Claim(ClaimTypes.NameIdentifier, "ONLY-FOR-TESTS-USER-ID") },
                expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new SigningCredentials(new SymmetricSecurityKey(
                    Encoding.UTF8.GetBytes("integration-tests-secret-key-with-at-least-32-characters")), SecurityAlgorithms.HmacSha256));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
            return request;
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
