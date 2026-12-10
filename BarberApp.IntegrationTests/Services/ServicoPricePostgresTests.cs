using BarberApp.Application.Services;
using BarberApp.Domain.Entities;
using BarberApp.Infrastructure.Data;
using BarberApp.Infrastructure.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace BarberApp.IntegrationTests.Services;

public sealed class ServicoPricePostgresTests
{
    [PostgresFact]
    public async Task AlterarPreco_DevePersistirLimitesECentavosSemModificarReservas_NoPostgres()
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("BARBERAPP_TEST_POSTGRES"));
        Assert.StartsWith("barberapp_test_", connection.Database);
        Assert.Equal("/var/run/postgresql", connection.Host);
        var options = new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection.ConnectionString).Options;
        await using var context = new AppDbContext(options);
        await context.Database.MigrateAsync();
        await context.Database.OpenConnectionAsync();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var cliente = new Cliente("ONLY-FOR-TESTS-CLIENT", $"{Guid.NewGuid():N}@example.test", "11999990000");
        var barbeiro = new Barbeiro("ONLY-FOR-TESTS-BARBER", "11999990001", null);
        var servico = new Servico("ONLY-FOR-TESTS-SERVICE", 40m, 30, "ONLY-FOR-TESTS-DESCRIPTION");
        context.AddRange(cliente, barbeiro, servico);
        await context.SaveChangesAsync();
        var bookingTime = new DateTime(2030, 1, 7, 13, 0, 0, DateTimeKind.Utc);
        var current = new Agendamento(cliente.Id, barbeiro.Id, servico.Id, bookingTime, 40m);
        var legacy = new Agendamento(cliente.Id, barbeiro.Id, servico.Id, bookingTime.AddHours(1));
        context.AddRange(current, legacy);
        await context.SaveChangesAsync();
        var service = new ServicoService(new ServicoRepository(context));

        foreach (var price in new[] { 0.01m, 50.99m, 99999999.99m })
        {
            var result = await service.AlterarPrecoAsync(servico.Id, price);
            Assert.NotNull(result);
            var freshOptions = new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(context.Database.GetDbConnection()).Options;
            await using var fresh = new AppDbContext(freshOptions);
            await fresh.Database.UseTransactionAsync(transaction.GetDbTransaction());
            var saved = await fresh.Servicos.AsNoTracking().SingleAsync(s => s.Id == servico.Id);
            Assert.Equal(price, saved.Preco);
            Assert.Equal("ONLY-FOR-TESTS-SERVICE", saved.Nome);
            Assert.Equal("ONLY-FOR-TESTS-DESCRIPTION", saved.Descricao);
            Assert.Equal(30, saved.DuracaoMinuto);
            Assert.True(saved.Ativo);
            Assert.NotNull(saved.AtualizadoEm);
            Assert.Equal(DateTimeKind.Utc, saved.AtualizadoEm!.Value.Kind);
            Assert.Equal(40m, await fresh.Agendamentos.Where(a => a.Id == current.Id)
                .Select(a => a.PrecoAgendado).SingleAsync());
            Assert.Null(await fresh.Agendamentos.Where(a => a.Id == legacy.Id)
                .Select(a => a.PrecoAgendado).SingleAsync());
        }
        Assert.Null(await service.AlterarPrecoAsync(Guid.NewGuid(), 50m));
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
