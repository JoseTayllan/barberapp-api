using BarberApp.Application.Services;
using BarberApp.Domain.Entities;
using BarberApp.Domain.Enums;
using BarberApp.Infrastructure.Data;
using BarberApp.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Xunit;

namespace BarberApp.IntegrationTests.Appointments;

public sealed class AgendamentoOverlapPostgresTests
{
    [PostgresFact]
    public async Task Sobreposicao_DeveCarregarDuracaoDaReservaECompararIntervalos_EmOutroContextoPostgres()
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("BARBERAPP_TEST_POSTGRES"));
        Assert.StartsWith("barberapp_test_", connection.Database);
        Assert.Equal("/var/run/postgresql", connection.Host);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection.ConnectionString).Options;
        await using var context = new AppDbContext(options);
        await context.Database.MigrateAsync();
        await context.Database.OpenConnectionAsync();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var future = DateTime.UtcNow.Date.AddDays(14);
        var day = DateTime.SpecifyKind(future.AddDays(((int)DayOfWeek.Monday - (int)future.DayOfWeek + 7) % 7),
            DateTimeKind.Unspecified);
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById("E. South America Standard Time");
        var cliente = new Cliente("ONLY-FOR-TESTS-CLIENT", $"{Guid.NewGuid():N}@example.test", "11999990000");
        var barbeiro = new Barbeiro("ONLY-FOR-TESTS-BARBER", "11999990001", null);
        var longo = new Servico("ONLY-FOR-TESTS-LONG", 40m, 120);
        var curto = new Servico("ONLY-FOR-TESTS-SHORT", 50.99m, 30);
        context.AddRange(cliente, barbeiro, longo, curto);
        context.DisponibilidadesBarbeiros.Add(new DisponibilidadeBarbeiro(barbeiro.Id, DiaSemana.Segunda,
            TimeSpan.FromHours(8), TimeSpan.FromHours(18)));
        var original = new Agendamento(cliente.Id, barbeiro.Id, longo.Id,
            TimeZoneInfo.ConvertTimeToUtc(day.AddHours(10), timeZone), 40m);
        context.Agendamentos.Add(original);
        await context.SaveChangesAsync();

        var freshOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(context.Database.GetDbConnection()).Options;
        await using (var fresh = new AppDbContext(freshOptions))
        {
            await fresh.Database.UseTransactionAsync(transaction.GetDbTransaction());
            var appointments = new AgendamentoRepository(fresh);
            var row = Assert.Single(await appointments.ObterPorBarbeiroEDataAsync(barbeiro.Id, original.DataHora));
            Assert.NotNull(row.Servico);
            Assert.Equal(longo.Id, row.Servico.Id);
            Assert.Equal(120, row.Servico.DuracaoMinuto);
            var barbers = new BarbeiroRepository(fresh);
            var service = new AgendamentoService(appointments, barbers, new ServicoRepository(fresh),
                new ClienteRepository(fresh), new ConfigurationBuilder().Build(),
                new DisponibilidadeService(new DisponibilidadeRepository(fresh), barbers),
                new ExcecaoAgendaService(new ExcecaoAgendaRepository(fresh), barbers));
            var slots = (await service.ObterHorariosDisponiveisAsync(barbeiro.Id, curto.Id, day)).ToList();
            Assert.False(Assert.Single(slots, s => s.Horario == "10:30").Disponivel);
            Assert.True(Assert.Single(slots, s => s.Horario == "12:00").Disponivel);
            var conflict = await Assert.ThrowsAsync<Exception>(() => service.CriarAsync(cliente.Email,
                barbeiro.Id, curto.Id, day.AddHours(10).AddMinutes(30), null));
            Assert.Equal("Já existe um agendamento neste horário para este barbeiro.", conflict.Message);
            Assert.Equal(1, await fresh.Agendamentos.CountAsync(a => a.BarbeiroId == barbeiro.Id));
            var accepted = await service.CriarAsync(cliente.Email, barbeiro.Id, curto.Id, day.AddHours(12), null);
            Assert.Equal(50.99m, accepted.PrecoAgendado);
        }

        await using (var verification = new AppDbContext(freshOptions))
        {
            await verification.Database.UseTransactionAsync(transaction.GetDbTransaction());
            var rows = await verification.Agendamentos.AsNoTracking().Where(a => a.BarbeiroId == barbeiro.Id).ToListAsync();
            Assert.Equal(2, rows.Count);
            var old = Assert.Single(rows, a => a.Id == original.Id);
            Assert.Equal(40m, old.PrecoAgendado);
            Assert.Equal(StatusAgendamento.Pendente, old.Status);
            Assert.Equal(original.DataHora, old.DataHora);
            Assert.Null(old.AtualizadoEm);
            var added = Assert.Single(rows, a => a.Id != original.Id);
            Assert.Equal(curto.Id, added.ServicoId);
            Assert.Equal(50.99m, added.PrecoAgendado);
            Assert.Equal(TimeZoneInfo.ConvertTimeToUtc(day.AddHours(12), timeZone), added.DataHora);
        }
        await transaction.RollbackAsync();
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
