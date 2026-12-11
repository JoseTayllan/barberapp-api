using System.IdentityModel.Tokens.Jwt;
using System.Globalization;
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

public sealed class AgendamentoDurationSnapshotTests
{
    [Theory]
    [InlineData(15)]
    [InlineData(75)]
    [InlineData(480)]
    public async Task Criar_DeveCapturarDuracaoDoServidorEManterDataUtc_QuandoDuracaoForValida(
        int durationMinutes)
    {
        using var scenario = new Cenario(durationMinutes);
        await scenario.PrepararAsync();

        using var response = await scenario.CriarAsync(startMinutes: 600);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var created = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        ValidarContratoCriacao(created.RootElement);
        Assert.Equal(scenario.ParaUtc(600), created.RootElement.GetProperty("dataHora").GetDateTime());
        Assert.Equal(DateTimeKind.Utc, created.RootElement.GetProperty("dataHora").GetDateTime().Kind);
        var id = created.RootElement.GetProperty("id").GetGuid();
        await scenario.ValidarDuracaoPersistidaAsync(id, durationMinutes);
        using var saved = await scenario.ObterAsync(id);
        ValidarCamposLegados(saved.RootElement, expectedCurrentPrice: 40m);
    }

    [Fact]
    public async Task Criar_DeveIgnorarDuracaoForjadaNoBody_EUsarCatalogoDoServidor()
    {
        using var scenario = new Cenario(initialDurationMinutes: 75);
        await scenario.PrepararAsync();

        using var response = await scenario.CriarAsync(
            startMinutes: 600,
            forgedDurationMinutes: 1);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var created = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        ValidarContratoCriacao(created.RootElement);
        var id = created.RootElement.GetProperty("id").GetGuid();
        await scenario.ValidarDuracaoPersistidaAsync(id, expectedDurationMinutes: 75);
    }

    [Fact]
    public async Task ReduzirDuracaoDoCatalogo_NaoDeveEncurtarReservaAnterior_ENovaReservaCapturaDuracaoNova()
    {
        using var scenario = new Cenario(initialDurationMinutes: 75);
        await scenario.PrepararAsync();
        var originalId = await scenario.CriarIdAsync(startMinutes: 600);

        await scenario.AlterarCatalogoAsync(durationMinutes: 15, price: 40m);

        using (var occupied = await scenario.CriarAsync(startMinutes: 660))
        {
            Assert.Equal(HttpStatusCode.BadRequest, occupied.StatusCode);
        }
        await scenario.ValidarHorarioAsync(scenario.Servico.Id, "11:00", expectedAvailable: false);
        await scenario.ValidarHorarioAsync(scenario.Servico.Id, "11:15", expectedAvailable: true);
        await scenario.ValidarDuracaoPersistidaAsync(originalId, expectedDurationMinutes: 75);

        using var next = await scenario.CriarAsync(startMinutes: 720);
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);
        using var created = JsonDocument.Parse(await next.Content.ReadAsStringAsync());
        var nextId = created.RootElement.GetProperty("id").GetGuid();
        await scenario.ValidarDuracaoPersistidaAsync(nextId, expectedDurationMinutes: 15);
        Assert.Equal(2, await scenario.ContarAgendamentosAsync());
    }

    [Fact]
    public async Task AumentarDuracaoDoCatalogo_NaoDeveAlongarReservaAnterior_EFronteiraPermaneceLivre()
    {
        using var scenario = new Cenario(initialDurationMinutes: 30);
        await scenario.PrepararAsync();
        var originalId = await scenario.CriarIdAsync(startMinutes: 600);

        await scenario.AlterarCatalogoAsync(durationMinutes: 120, price: 40m);

        await scenario.ValidarHorarioAsync(
            scenario.ServicoConsulta.Id,
            "10:30",
            expectedAvailable: true);
        using var boundary = await scenario.CriarAsync(startMinutes: 630);
        Assert.Equal(HttpStatusCode.Created, boundary.StatusCode);
        using var created = JsonDocument.Parse(await boundary.Content.ReadAsStringAsync());
        await scenario.ValidarDuracaoPersistidaAsync(
            created.RootElement.GetProperty("id").GetGuid(),
            expectedDurationMinutes: 120);
        await scenario.ValidarDuracaoPersistidaAsync(originalId, expectedDurationMinutes: 30);
        Assert.Equal(2, await scenario.ContarAgendamentosAsync());
    }

    [Fact]
    public async Task AtualizarCatalogo_DevePreservarPrecoEDuracaoCombinados_AplicandoNovosValoresSoANovaReserva()
    {
        using var scenario = new Cenario(initialDurationMinutes: 75, initialPrice: 40m);
        await scenario.PrepararAsync();
        var originalId = await scenario.CriarIdAsync(startMinutes: 600);

        await scenario.AlterarCatalogoAsync(durationMinutes: 15, price: 50m);

        using (var original = await scenario.ObterAsync(originalId))
        {
            ValidarPrecoCombinado(original.RootElement, expectedPrice: 40m);
            ValidarCamposLegados(original.RootElement, expectedCurrentPrice: 50m);
        }
        await scenario.ValidarDuracaoPersistidaAsync(originalId, expectedDurationMinutes: 75);

        using var next = await scenario.CriarAsync(startMinutes: 720);
        Assert.Equal(HttpStatusCode.Created, next.StatusCode);
        using var created = JsonDocument.Parse(await next.Content.ReadAsStringAsync());
        ValidarPrecoCombinado(created.RootElement, expectedPrice: 50m);
        await scenario.ValidarDuracaoPersistidaAsync(
            created.RootElement.GetProperty("id").GetGuid(),
            expectedDurationMinutes: 15);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(481)]
    public async Task Criar_DeveRecusarDuracaoInvalidaDoCatalogoSemGravarReserva(
        int invalidDurationMinutes)
    {
        using var scenario = new Cenario(invalidDurationMinutes);
        await scenario.PrepararAsync();

        using var response = await scenario.CriarAsync(startMinutes: 600);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await scenario.ContarAgendamentosAsync());
    }

    private static void ValidarContratoCriacao(JsonElement row)
    {
        Assert.Equal(
            new[] { "dataHora", "id", "precoAgendado", "status" },
            row.EnumerateObject().Select(property => property.Name).OrderBy(name => name).ToArray());
    }

    private static void ValidarPrecoCombinado(JsonElement row, decimal expectedPrice)
    {
        Assert.True(
            row.TryGetProperty("precoAgendado", out var price),
            "A evolução da duração não pode remover o snapshot de preço existente.");
        Assert.Equal(expectedPrice, price.GetDecimal());
    }

    private static void ValidarCamposLegados(JsonElement row, decimal expectedCurrentPrice)
    {
        Assert.Equal(
            new[]
            {
                "dataHora",
                "id",
                "nomeBarbeiro",
                "nomeCliente",
                "nomeServico",
                "precoAgendado",
                "precoServico",
                "status"
            },
            row.EnumerateObject().Select(property => property.Name).OrderBy(name => name).ToArray());
        Assert.NotEqual(Guid.Empty, row.GetProperty("id").GetGuid());
        Assert.Equal("Cliente de teste", row.GetProperty("nomeCliente").GetString());
        Assert.Equal("Barbeiro de teste", row.GetProperty("nomeBarbeiro").GetString());
        Assert.Equal("Serviço de teste", row.GetProperty("nomeServico").GetString());
        Assert.Equal(expectedCurrentPrice, row.GetProperty("precoServico").GetDecimal());
        Assert.Equal(DateTimeKind.Utc, row.GetProperty("dataHora").GetDateTime().Kind);
        Assert.False(string.IsNullOrWhiteSpace(row.GetProperty("status").GetString()));
    }

    private sealed class Cenario : IDisposable
    {
        private const string Endpoint = "/api/agendamentos";
        private const string JwtSecret =
            "integration-tests-secret-key-with-at-least-32-characters";
        private readonly int _initialDurationMinutes;
        private readonly decimal _initialPrice;
        private readonly DateTime _bookingDay;

        public WebApplicationFactory<BarberApp.API.Controllers.ServicosController> Factory { get; }
        public HttpClient Client { get; }
        public Cliente Cliente { get; } =
            new("Cliente de teste", "duration-snapshot@example.test", "11999990000");
        public Barbeiro Barbeiro { get; } =
            new("Barbeiro de teste", "11999990001", null);
        public Servico Servico { get; private set; } = null!;
        public Servico ServicoConsulta { get; private set; } = null!;

        public Cenario(int initialDurationMinutes, decimal initialPrice = 40m)
        {
            _initialDurationMinutes = initialDurationMinutes;
            _initialPrice = initialPrice;
            var minimumDate = DateTime.UtcNow.Date.AddDays(14);
            _bookingDay = DateTime.SpecifyKind(
                minimumDate.AddDays(
                    ((int)DayOfWeek.Monday - (int)minimumDate.DayOfWeek + 7) % 7),
                DateTimeKind.Unspecified);
            var databaseName = $"AgendamentoDurationSnapshot-{Guid.NewGuid()}";

            Factory = new BarberAppApiFactory().WithWebHostBuilder(builder =>
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<AppDbContext>();
                    services.RemoveAll<DbContextOptions<AppDbContext>>();
                    services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
                    services.AddDbContext<AppDbContext>(options =>
                        options.UseInMemoryDatabase(databaseName));
                    services.RemoveAll<IHttpClientFactory>();
                    services.AddSingleton<IHttpClientFactory>(new ProvedorProibido());
                }));
            Client = Factory.CreateClient(new WebApplicationFactoryClientOptions
            {
                AllowAutoRedirect = false
            });
        }

        public DateTime ParaUtc(int startMinutes)
        {
            return TimeZoneInfo.ConvertTimeToUtc(
                _bookingDay.AddMinutes(startMinutes),
                TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time"));
        }

        public async Task PrepararAsync()
        {
            Servico = new Servico(
                "Serviço de teste",
                _initialPrice,
                _initialDurationMinutes,
                "ONLY-FOR-TESTS-DURATION-SNAPSHOT");
            ServicoConsulta = new Servico(
                "Serviço auxiliar de consulta",
                1m,
                30,
                "ONLY-FOR-TESTS-DURATION-QUERY");
            using var scope = Factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.AddRange(Cliente, Barbeiro, Servico, ServicoConsulta);
            context.DisponibilidadesBarbeiros.Add(new DisponibilidadeBarbeiro(
                Barbeiro.Id,
                DiaSemana.Segunda,
                TimeSpan.FromHours(8),
                TimeSpan.FromHours(24)));
            await context.SaveChangesAsync();
        }

        public async Task<HttpResponseMessage> CriarAsync(
            int startMinutes,
            int? forgedDurationMinutes = null)
        {
            using var request = Request(HttpMethod.Post, Endpoint);
            request.Content = forgedDurationMinutes.HasValue
                ? JsonContent.Create(new
                {
                    barbeiroId = Barbeiro.Id,
                    servicoId = Servico.Id,
                    dataHora = _bookingDay.AddMinutes(startMinutes),
                    observacao = "ONLY-FOR-TESTS-DURATION-SNAPSHOT",
                    duracaoAgendadaMinutos = forgedDurationMinutes.Value
                })
                : JsonContent.Create(new
                {
                    barbeiroId = Barbeiro.Id,
                    servicoId = Servico.Id,
                    dataHora = _bookingDay.AddMinutes(startMinutes),
                    observacao = "ONLY-FOR-TESTS-DURATION-SNAPSHOT"
                });

            return await Client.SendAsync(request);
        }

        public async Task<Guid> CriarIdAsync(int startMinutes)
        {
            using var response = await CriarAsync(startMinutes);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return json.RootElement.GetProperty("id").GetGuid();
        }

        public async Task<JsonDocument> ObterAsync(Guid id)
        {
            using var request = Request(HttpMethod.Get, $"{Endpoint}/{id}");
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        }

        public async Task AlterarCatalogoAsync(int durationMinutes, decimal price)
        {
            using var scope = Factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var service = await context.Servicos.SingleAsync(row => row.Id == Servico.Id);
            service.Atualizar(service.Nome, price, durationMinutes, service.Descricao);
            await context.SaveChangesAsync();
        }

        public async Task ValidarDuracaoPersistidaAsync(
            Guid appointmentId,
            int expectedDurationMinutes)
        {
            using var scope = Factory.Services.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var property = context.Model
                .FindEntityType(typeof(Agendamento))!
                .FindProperty("DuracaoAgendadaMinutos");
            Assert.NotNull(property);
            Assert.Equal(typeof(int?), property.ClrType);
            Assert.True(property.IsNullable);
            var appointment = await context.Agendamentos.SingleAsync(row => row.Id == appointmentId);
            Assert.Equal(
                expectedDurationMinutes,
                context.Entry(appointment)
                    .Property<int?>("DuracaoAgendadaMinutos")
                    .CurrentValue);
        }

        public async Task ValidarHorarioAsync(
            Guid serviceId,
            string time,
            bool expectedAvailable)
        {
            var date = _bookingDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{Endpoint}/horarios-disponiveis?barbeiroId={Barbeiro.Id}&servicoId={serviceId}&data={date}");
            request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
            using var response = await Client.SendAsync(request);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var slot = Assert.Single(
                json.RootElement.EnumerateArray(),
                row => row.GetProperty("horario").GetString() == time);
            Assert.Equal(expectedAvailable, slot.GetProperty("disponivel").GetBoolean());
        }

        public async Task<int> ContarAgendamentosAsync()
        {
            using var scope = Factory.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .Agendamentos
                .AsNoTracking()
                .CountAsync();
        }

        private HttpRequestMessage Request(HttpMethod method, string path)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
            var token = new JwtSecurityToken(
                issuer: "BarberApp.IntegrationTests",
                audience: "BarberApp.IntegrationTests",
                claims:
                [
                    new Claim(ClaimTypes.Role, "Cliente"),
                    new Claim(ClaimTypes.Email, Cliente.Email),
                    new Claim(ClaimTypes.NameIdentifier, "ONLY-FOR-TESTS-CLIENT-ID")
                ],
                expires: DateTime.UtcNow.AddMinutes(5),
                signingCredentials: new SigningCredentials(
                    new SymmetricSecurityKey(Encoding.UTF8.GetBytes(JwtSecret)),
                    SecurityAlgorithms.HmacSha256));
            request.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                new JwtSecurityTokenHandler().WriteToken(token));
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
                throw new InvalidOperationException(
                    "ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
        }
    }
}
