using System.Data.Common;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BarberApp.API.Controllers;
using BarberApp.Domain.Entities;
using BarberApp.Domain.Enums;
using BarberApp.Infrastructure.Data;
using BarberApp.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Xunit;

namespace BarberApp.IntegrationTests.Appointments;

public sealed class AgendamentoConsistencyRiskTests
{
    private const string InternalMarker = "ONLY-FOR-TESTS-INTERNAL SELECT FOR UPDATE";

    [PostgresFact]
    public async Task ConsultarHorarios_DeveConsiderarReservaAntigaQueTerminaNoDiaLocalSeguinte()
    {
        await using var scenario = await AgendaPostgresScenario.CriarAsync();
        var data = await PrepararAsync(scenario);
        var longo = new Servico("ONLY-FOR-TESTS-LEGACY-SERVICE", 40m, 120);
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time");
        var original = new Agendamento(data.Cliente.Id, data.Barbeiro.Id, longo.Id,
            TimeZoneInfo.ConvertTimeToUtc(data.Segunda.AddHours(23).AddMinutes(30), timeZone), 40m, 120);
        await using (var seed = scenario.CriarContexto())
        {
            seed.AddRange(longo, original);
            await seed.SaveChangesAsync();
        }
        using var factory = CriarFactory(scenario);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var date = data.Segunda.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"/api/agendamentos/horarios-disponiveis?barbeiroId={data.Barbeiro.Id}&servicoId={data.Servico.Id}&data={date}");
        request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var slots = json.RootElement.EnumerateArray().ToArray();
        Assert.False(Assert.Single(slots, slot => slot.GetProperty("horario").GetString() == "00:30")
            .GetProperty("disponivel").GetBoolean());
        Assert.True(Assert.Single(slots, slot => slot.GetProperty("horario").GetString() == "01:30")
            .GetProperty("disponivel").GetBoolean());
        await using var verification = scenario.CriarContexto();
        var saved = Assert.Single(await verification.Agendamentos.AsNoTracking().ToListAsync());
        Assert.Equal(original.Id, saved.Id);
        Assert.Equal(original.DataHora, saved.DataHora);
        Assert.Equal(120, saved.DuracaoAgendadaMinutos);
        Assert.Equal(40m, saved.PrecoAgendado);
        Assert.Equal(StatusAgendamento.Pendente, saved.Status);
    }

    [PostgresFact]
    public async Task Criar_DeveOcultarDetalhesInternos_QuandoBloqueioDoBancoFalharSemGravarReserva()
    {
        await using var scenario = await AgendaPostgresScenario.CriarAsync();
        var data = await PrepararAsync(scenario);
        var failure = new FalhaNoLockInterceptor();
        using var factory = CriarFactory(scenario, failure);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var request = CriarRequest(data);

        using var response = await client.SendAsync(request);

        Assert.True(failure.FoiAcionado, "A recusa deve ocorrer na operação de lock, não na validação anterior.");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(InternalMarker, body, StringComparison.Ordinal);
        Assert.DoesNotContain("FOR UPDATE", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PostgresException", body, StringComparison.Ordinal);
        using var json = JsonDocument.Parse(body);
        Assert.Equal(new[] { "mensagem" }, json.RootElement.EnumerateObject().Select(property => property.Name).ToArray());
        Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("mensagem").GetString()));
        await using var verification = scenario.CriarContexto();
        Assert.Equal(0, await verification.Agendamentos.CountAsync());
    }

    private static async Task<Dados> PrepararAsync(AgendaPostgresScenario scenario)
    {
        var future = DateTime.UtcNow.Date.AddDays(14);
        var monday = DateTime.SpecifyKind(
            future.AddDays(((int)DayOfWeek.Monday - (int)future.DayOfWeek + 7) % 7), DateTimeKind.Unspecified);
        var cliente = new Cliente("ONLY-FOR-TESTS-CLIENT", $"{Guid.NewGuid():N}@example.test", "11999990000");
        var barbeiro = new Barbeiro("ONLY-FOR-TESTS-BARBER", "11999990001", null);
        var servico = new Servico("ONLY-FOR-TESTS-SERVICE", 50.99m, 30);
        await using var seed = scenario.CriarContexto();
        seed.AddRange(cliente, barbeiro, servico);
        seed.DisponibilidadesBarbeiros.AddRange(
            new DisponibilidadeBarbeiro(barbeiro.Id, DiaSemana.Segunda, TimeSpan.FromHours(8), TimeSpan.FromHours(18)),
            new DisponibilidadeBarbeiro(barbeiro.Id, DiaSemana.Terca, TimeSpan.Zero, TimeSpan.FromHours(3)));
        await seed.SaveChangesAsync();
        return new Dados(cliente, barbeiro, servico, monday);
    }

    private static WebApplicationFactory<ServicosController> CriarFactory(
        AgendaPostgresScenario scenario, params IInterceptor[] interceptors) =>
        new BarberAppApiFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options
                .UseNpgsql(scenario.ConnectionString, postgres =>
                    postgres.MigrationsHistoryTable("__EFMigrationsHistory", scenario.Schema))
                .AddInterceptors(interceptors));
            services.RemoveAll<IHttpClientFactory>();
            services.AddSingleton<IHttpClientFactory>(new ProvedorProibido());
        }));

    private static HttpRequestMessage CriarRequest(Dados data)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/agendamentos");
        request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
        var token = new JwtSecurityToken(issuer: "BarberApp.IntegrationTests", audience: "BarberApp.IntegrationTests",
            claims: new[] { new Claim(ClaimTypes.Role, "Cliente"), new Claim(ClaimTypes.Email, data.Cliente.Email),
                new Claim(ClaimTypes.NameIdentifier, "ONLY-FOR-TESTS-USER-ID") },
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes("integration-tests-secret-key-with-at-least-32-characters")), SecurityAlgorithms.HmacSha256));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        request.Content = JsonContent.Create(new
        {
            barbeiroId = data.Barbeiro.Id,
            servicoId = data.Servico.Id,
            dataHora = data.Segunda.AddHours(10),
            observacao = "ONLY-FOR-TESTS-FAILED-LOCK"
        });
        return request;
    }

    private sealed record Dados(Cliente Cliente, Barbeiro Barbeiro, Servico Servico, DateTime Segunda);

    private sealed class FalhaNoLockInterceptor : DbCommandInterceptor
    {
        public bool FoiAcionado { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FOR UPDATE", StringComparison.OrdinalIgnoreCase))
            {
                FoiAcionado = true;
                throw new PostgresException(InternalMarker, "ERROR", "ERROR", PostgresErrorCodes.SyntaxError);
            }
            return ValueTask.FromResult(result);
        }
    }

    private sealed class ProvedorProibido : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            throw new InvalidOperationException("ONLY-FOR-TESTS-NO-REMOTE-CALL-ALLOWED");
    }

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BARBERAPP_TEST_POSTGRES")))
                Skip = "Defina BARBERAPP_TEST_POSTGRES para o banco isolado WSL; nunca use o banco real.";
        }
    }
}
