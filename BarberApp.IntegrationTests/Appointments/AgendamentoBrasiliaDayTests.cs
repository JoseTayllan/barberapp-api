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

public sealed class AgendamentoBrasiliaDayTests
{
    [Theory]
    [InlineData(1320, 60, "22:00", false)]
    [InlineData(1380, 60, "23:30", false)]
    [InlineData(1230, 120, "21:00", false)]
    [InlineData(1230, 120, "22:30", true)]
    [InlineData(1320, 60, "21:30", true)]
    public async Task ConsultarHorarios_DeveConsiderarDiaDeBrasilia_QuandoReservaEstiverAposViradaUtc(
        int existingStart, int existingDuration, string slot, bool available)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync(existingStart, existingDuration);
        await scenario.ValidarHorarioAsync(slot, available);
        await scenario.ValidarPersistenciaAsync(1);
    }

    [Theory]
    [InlineData(1230, 120, 1260, 400)]
    [InlineData(1230, 120, 1320, 400)]
    [InlineData(1230, 120, 1350, 201)]
    [InlineData(1320, 60, 1350, 400)]
    [InlineData(1320, 60, 1380, 201)]
    public async Task Criar_DeveCompararIntervalosAtravesDaMeiaNoiteUtc_RespeitandoDiaLocal(
        int existingStart, int existingDuration, int requestedStart, int expected)
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync(existingStart, existingDuration);
        using var response = await scenario.CriarAsync(requestedStart);
        Assert.Equal((HttpStatusCode)expected, response.StatusCode);
        if (expected == 201)
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal(scenario.ParaUtc(requestedStart), json.RootElement.GetProperty("dataHora").GetDateTime());
            Assert.Equal(50.99m, json.RootElement.GetProperty("precoAgendado").GetDecimal());
            Assert.Equal("Pendente", json.RootElement.GetProperty("status").GetString());
            Assert.NotNull(response.Headers.Location);
        }
        else
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Assert.Equal("Já existe um agendamento neste horário para este barbeiro.",
                json.RootElement.GetProperty("mensagem").GetString());
        }
        await scenario.ValidarPersistenciaAsync(expected == 201 ? 2 : 1, expected == 201 ? requestedStart : null);
    }

    [Fact]
    public async Task Criar_DevePreservarFechamentoLocal_QuandoAtendimentoUltrapassar24Horas()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync(1080, 30);
        using var response = await scenario.CriarAsync(1425);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Contains("Horário fora do expediente.", json.RootElement.GetProperty("mensagem").GetString());
        await scenario.ValidarPersistenciaAsync(1);
    }

    [Fact]
    public async Task ConsultarHorarios_DeveManterDiaSeguinteLivre_QuandoReservaForDoDiaLocalAnterior()
    {
        using var scenario = new Cenario();
        await scenario.PrepararAsync(1320, 60);
        await scenario.ValidarHorarioAsync("22:00", true, dayOffset: 1);
        await scenario.ValidarPersistenciaAsync(1);
    }

    private sealed class Cenario : IDisposable
    {
        private readonly WebApplicationFactory<BarberApp.API.Controllers.ServicosController> _factory;
        private readonly HttpClient _client;
        private readonly Cliente _cliente = new("Cliente de teste", "brasilia-day@example.test", "11999990000");
        private readonly Barbeiro _barbeiro = new("Barbeiro de teste", "11999990001", null);
        private readonly Servico _solicitado = new("Serviço solicitado", 50.99m, 30);
        private readonly DateTime _day;
        private Agendamento _existing = null!;

        public Cenario()
        {
            var future = DateTime.UtcNow.Date.AddDays(14);
            _day = DateTime.SpecifyKind(future.AddDays(((int)DayOfWeek.Monday - (int)future.DayOfWeek + 7) % 7),
                DateTimeKind.Unspecified);
            var database = $"BrasiliaDay-{Guid.NewGuid()}";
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

        public DateTime ParaUtc(int minutes) => TimeZoneInfo.ConvertTimeToUtc(_day.AddMinutes(minutes),
            TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time"));

        public async Task PrepararAsync(int start, int duration)
        {
            using var scope = _factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var anterior = new Servico("Serviço anterior", 40m, duration);
            context.AddRange(_cliente, _barbeiro, _solicitado, anterior);
            foreach (var day in new[] { DiaSemana.Segunda, DiaSemana.Terca })
            {
                context.DisponibilidadesBarbeiros.Add(new DisponibilidadeBarbeiro(_barbeiro.Id, day,
                    TimeSpan.FromHours(18), TimeSpan.FromHours(24)));
            }
            _existing = new Agendamento(_cliente.Id, _barbeiro.Id, anterior.Id, ParaUtc(start), 40m);
            context.Agendamentos.Add(_existing);
            await context.SaveChangesAsync();
        }

        public async Task<HttpResponseMessage> CriarAsync(int start)
        {
            using var request = Request(HttpMethod.Post, "/api/agendamentos", authenticated: true);
            request.Content = JsonContent.Create(new
            {
                barbeiroId = _barbeiro.Id,
                servicoId = _solicitado.Id,
                dataHora = _day.AddMinutes(start),
                observacao = "ONLY-FOR-TESTS-BRASILIA-DAY"
            });
            return await _client.SendAsync(request);
        }

        public async Task ValidarHorarioAsync(string slot, bool available, int dayOffset = 0)
        {
            var date = _day.AddDays(dayOffset).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            using var request = Request(HttpMethod.Get,
                $"/api/agendamentos/horarios-disponiveis?barbeiroId={_barbeiro.Id}&servicoId={_solicitado.Id}&data={date}",
                authenticated: false);
            using var response = await _client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var row = Assert.Single(json.RootElement.EnumerateArray(), item => item.GetProperty("horario").GetString() == slot);
            Assert.Equal(available, row.GetProperty("disponivel").GetBoolean());
            Assert.Equal(new[] { "disponivel", "horario" },
                row.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToArray());
        }

        public async Task ValidarPersistenciaAsync(int count, int? requestedStart = null)
        {
            using var scope = _factory.Services.CreateScope();
            var rows = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Agendamentos.AsNoTracking().ToListAsync();
            Assert.Equal(count, rows.Count);
            var old = Assert.Single(rows, a => a.Id == _existing.Id);
            Assert.Equal(_existing.DataHora, old.DataHora);
            Assert.Equal(_existing.BarbeiroId, old.BarbeiroId);
            Assert.Equal(_existing.ClienteId, old.ClienteId);
            Assert.Equal(_existing.ServicoId, old.ServicoId);
            Assert.Equal(40m, old.PrecoAgendado);
            Assert.Equal(StatusAgendamento.Pendente, old.Status);
            Assert.Null(old.AtualizadoEm);
            if (requestedStart.HasValue)
            {
                var added = Assert.Single(rows, a => a.Id != _existing.Id);
                Assert.Equal(ParaUtc(requestedStart.Value), added.DataHora);
                Assert.Equal(_barbeiro.Id, added.BarbeiroId);
                Assert.Equal(_solicitado.Id, added.ServicoId);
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
            _client.Dispose();
            _factory.Dispose();
        }

        private sealed class ProvedorProibido : IHttpClientFactory
        {
            public HttpClient CreateClient(string name) =>
                throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
        }
    }
}
