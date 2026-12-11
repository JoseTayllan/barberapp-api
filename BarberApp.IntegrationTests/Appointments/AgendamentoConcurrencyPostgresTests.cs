using System.Data;
using System.Data.Common;
using System.Diagnostics;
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

public sealed class AgendamentoConcurrencyPostgresTests
{
    [PostgresTheory]
    [InlineData(600, 600, 1)]
    [InlineData(600, 615, 1)]
    [InlineData(600, 630, 2)]
    public async Task Criar_DeveAdmitirSomenteIntervalosLivres_EntreDuasInstanciasConcorrentes(
        int firstStart, int secondStart, int expectedCount)
    {
        await using var scenario = await AgendaPostgresScenario.CriarAsync();
        var gate = new CoordenacaoGravacao();
        using var firstFactory = CriarFactory(scenario, gate, 1);
        using var secondFactory = CriarFactory(scenario, gate, 2);
        using var firstClient = firstFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var secondClient = secondFactory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        firstClient.Timeout = secondClient.Timeout = TimeSpan.FromSeconds(30);
        var future = DateTime.UtcNow.Date.AddDays(14);
        var day = DateTime.SpecifyKind(future.AddDays(((int)DayOfWeek.Monday - (int)future.DayOfWeek + 7) % 7),
            DateTimeKind.Unspecified);
        var cliente = new Cliente("ONLY-FOR-TESTS-CLIENT", $"{Guid.NewGuid():N}@example.test", "11999990000");
        var barbeiro = new Barbeiro("ONLY-FOR-TESTS-BARBER", "11999990001", null);
        var servico = new Servico("ONLY-FOR-TESTS-SERVICE", 50.99m, 30);
        await using (var seed = scenario.CriarContexto())
        {
            seed.AddRange(cliente, barbeiro, servico);
            seed.DisponibilidadesBarbeiros.Add(new DisponibilidadeBarbeiro(barbeiro.Id, DiaSemana.Segunda,
                TimeSpan.FromHours(8), TimeSpan.FromHours(18)));
            await seed.SaveChangesAsync();
        }
        using var firstRequest = Request(cliente.Email, barbeiro.Id, servico.Id, day.AddMinutes(firstStart));
        using var secondRequest = Request(cliente.Email, barbeiro.Id, servico.Id, day.AddMinutes(secondStart));
        Task<HttpResponseMessage>? firstTask = null;
        Task<HttpResponseMessage>? secondTask = null;
        using var requestsCancellation = new CancellationTokenSource(TimeSpan.FromSeconds(35));
        gate.Armar();
        try
        {
            firstTask = firstClient.SendAsync(firstRequest, requestsCancellation.Token);
            await gate.PrimeiraGravacao.WaitAsync(TimeSpan.FromSeconds(15));
            secondTask = secondClient.SendAsync(secondRequest, requestsCancellation.Token);
            await gate.AguardarSegundaGravacaoOuLockAsync(scenario.ConnectionString);
            Assert.True(gate.PrimeiroPid > 0, "A primeira instância deve usar um backend PostgreSQL real.");
            Assert.True(gate.SegundoPid > 0, "A segunda instância deve usar um backend PostgreSQL real.");
            Assert.NotEqual(gate.PrimeiroPid, gate.SegundoPid);
            gate.Liberar();
            using var first = await firstTask.WaitAsync(TimeSpan.FromSeconds(20));
            using var second = await secondTask.WaitAsync(TimeSpan.FromSeconds(20));
            var responses = new[] { first, second };
            var expected = expectedCount == 1
                ? new[] { HttpStatusCode.Created, HttpStatusCode.BadRequest }
                : new[] { HttpStatusCode.Created, HttpStatusCode.Created };
            Assert.Equal(expected, responses.Select(r => r.StatusCode).OrderBy(status => (int)status).ToArray());
            foreach (var response in responses)
            {
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                if (response.StatusCode == HttpStatusCode.Created)
                {
                    Assert.NotNull(response.Headers.Location);
                    Assert.NotEqual(Guid.Empty, json.RootElement.GetProperty("id").GetGuid());
                    Assert.Equal("Pendente", json.RootElement.GetProperty("status").GetString());
                    Assert.Equal(50.99m, json.RootElement.GetProperty("precoAgendado").GetDecimal());
                }
                else
                {
                    Assert.Equal("Já existe um agendamento neste horário para este barbeiro.",
                        json.RootElement.GetProperty("mensagem").GetString());
                    Assert.Equal(new[] { "mensagem" }, json.RootElement.EnumerateObject().Select(p => p.Name).ToArray());
                }
            }
            await using var verification = scenario.CriarContexto();
            var rows = await verification.Agendamentos.AsNoTracking().ToListAsync();
            Assert.Equal(expectedCount, rows.Count);
            var timeZone = TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time");
            foreach (var row in rows)
            {
                Assert.Equal(barbeiro.Id, row.BarbeiroId);
                Assert.Equal(cliente.Id, row.ClienteId);
                Assert.Equal(servico.Id, row.ServicoId);
                Assert.Equal(50.99m, row.PrecoAgendado);
                Assert.Equal(StatusAgendamento.Pendente, row.Status);
                Assert.Contains(row.DataHora, new[]
                {
                    TimeZoneInfo.ConvertTimeToUtc(day.AddMinutes(firstStart), timeZone),
                    TimeZoneInfo.ConvertTimeToUtc(day.AddMinutes(secondStart), timeZone)
                });
            }
        }
        finally
        {
            gate.Liberar();
            requestsCancellation.Cancel();
            await Task.WhenAll(FinalizarAsync(firstTask), FinalizarAsync(secondTask));
        }
    }

    private static async Task FinalizarAsync(Task<HttpResponseMessage>? task)
    {
        if (task is null) return;
        try
        {
            using var response = await task.WaitAsync(TimeSpan.FromSeconds(15));
        }
        catch (OperationCanceledException)
        {
            // Cancelamento é esperado no cleanup quando o corpo do teste falha.
        }
        catch (HttpRequestException)
        {
            // A falha de envio já foi observada pelo corpo do teste.
        }
    }

    private static WebApplicationFactory<ServicosController> CriarFactory(
        AgendaPostgresScenario scenario, CoordenacaoGravacao gate, int host) =>
        new BarberAppApiFactory().WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<AppDbContext>();
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options => options
                .UseNpgsql(scenario.ConnectionString, postgres =>
                    postgres.MigrationsHistoryTable("__EFMigrationsHistory", scenario.Schema))
                .AddInterceptors(new GravacaoInterceptor(gate, host)));
            services.RemoveAll<IHttpClientFactory>();
            services.AddSingleton<IHttpClientFactory>(new ProvedorProibido());
        }));

    private static HttpRequestMessage Request(string email, Guid barber, Guid service, DateTime time)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/agendamentos");
        request.Headers.Add("X-API-Key", BarberAppApiFactory.ApiKey);
        var token = new JwtSecurityToken(issuer: "BarberApp.IntegrationTests", audience: "BarberApp.IntegrationTests",
            claims: new[] { new Claim(ClaimTypes.Role, "Cliente"), new Claim(ClaimTypes.Email, email),
                new Claim(ClaimTypes.NameIdentifier, "ONLY-FOR-TESTS-USER-ID") },
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes("integration-tests-secret-key-with-at-least-32-characters")), SecurityAlgorithms.HmacSha256));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
        request.Content = JsonContent.Create(new
        {
            barbeiroId = barber,
            servicoId = service,
            dataHora = time,
            observacao = "ONLY-FOR-TESTS-CONCURRENT-BOOKING"
        });
        return request;
    }

    private sealed class CoordenacaoGravacao
    {
        private readonly TaskCompletionSource<bool> _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _second = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _armed;
        private int _firstPid;
        private int _secondPid;
        public Task PrimeiraGravacao => _first.Task;
        public int PrimeiroPid => Volatile.Read(ref _firstPid);
        public int SegundoPid => Volatile.Read(ref _secondPid);
        public bool Armada => Volatile.Read(ref _armed) != 0;
        public void Armar() => Volatile.Write(ref _armed, 1);
        public void Liberar() => _release.TrySetResult(true);

        public void ObservarPid(DbCommand command, int host)
        {
            if (!Armada || command.Connection is not NpgsqlConnection connection || connection.State != ConnectionState.Open)
                return;
            if (host == 1) Volatile.Write(ref _firstPid, connection.ProcessID);
            else Volatile.Write(ref _secondPid, connection.ProcessID);
        }

        public async Task PausarAsync(int host, CancellationToken cancellationToken)
        {
            if (host == 1) _first.TrySetResult(true);
            else _second.TrySetResult(true);
            await _release.Task.WaitAsync(TimeSpan.FromSeconds(20), cancellationToken);
        }

        public async Task AguardarSegundaGravacaoOuLockAsync(string connectionString)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            var timer = Stopwatch.StartNew();
            while (timer.Elapsed < TimeSpan.FromSeconds(12))
            {
                if (_second.Task.IsCompleted) return;
                if (SegundoPid != 0)
                {
                    await using var command = new NpgsqlCommand("SELECT @first = ANY(pg_blocking_pids(@second))", connection);
                    command.Parameters.AddWithValue("first", PrimeiroPid);
                    command.Parameters.AddWithValue("second", SegundoPid);
                    if (await command.ExecuteScalarAsync() is true) return;
                }
                await Task.WhenAny(_second.Task, Task.Delay(20));
            }
            Assert.Fail("A segunda instância não chegou à gravação nem ficou aguardando lock da primeira no PostgreSQL.");
        }
    }

    private sealed class GravacaoInterceptor(CoordenacaoGravacao gate, int host) : DbCommandInterceptor
    {
        private int _paused;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            await AntesDeExecutarAsync(command, cancellationToken);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await AntesDeExecutarAsync(command, cancellationToken);
            return result;
        }

        public override async ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            await AntesDeExecutarAsync(command, cancellationToken);
            return result;
        }

        private async Task AntesDeExecutarAsync(DbCommand command, CancellationToken cancellationToken)
        {
            gate.ObservarPid(command, host);
            // Pausa antes da escrita: ambas as instâncias já fizeram suas verificações.
            // Um lock somente em memória não satisfaz a espera observada no PostgreSQL.
            if (gate.Armada && command.CommandText.Contains("INSERT INTO \"Agendamentos\"", StringComparison.OrdinalIgnoreCase) &&
                Interlocked.Exchange(ref _paused, 1) == 0)
                await gate.PausarAsync(host, cancellationToken);
        }
    }

    private sealed class ProvedorProibido : IHttpClientFactory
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
