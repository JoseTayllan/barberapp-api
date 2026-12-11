using BarberApp.Domain.Entities;
using BarberApp.Infrastructure.Data;
using BarberApp.IntegrationTests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Xunit;

namespace BarberApp.IntegrationTests.Appointments;

public sealed class AgendamentoDurationMigrationTests
{
    private const string PriceSnapshotMigration = "20261024233033_AddPrecoAgendado";

    [PostgresFact]
    public async Task Migration_DeveEstimarDuracaoLegadaEPreservarSnapshotMesmoSeCatalogoMudar()
    {
        await using var scenario = await AgendaPostgresScenario.CriarAsync(migrar: false);
        await using var context = scenario.CriarContexto();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PriceSnapshotMigration);
        var seeded = await SeedLegacyAppointmentAsync(context, serviceDuration: 120);

        await migrator.MigrateAsync();

        var column = await ReadDurationColumnAsync(context, scenario.Schema);
        Assert.True(column.Exists, "A migration deve criar fisicamente DuracaoAgendadaMinutos antes do backfill.");
        Assert.Equal("integer", column.DataType);
        Assert.Equal("YES", column.IsNullable);
        Assert.Null(column.DefaultValue);

        var durationProperty = context.Model.FindEntityType(typeof(Agendamento))!
            .FindProperty("DuracaoAgendadaMinutos");
        Assert.NotNull(durationProperty);
        Assert.Equal(typeof(int?), durationProperty.ClrType);
        Assert.True(durationProperty.IsNullable);

        Assert.Equal(120, await ReadAppointmentDurationAsync(context, seeded.AppointmentId));
        Assert.Equal(40m, await ReadAppointmentPriceAsync(context, seeded.AppointmentId));

        await context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Servicos\" SET \"DuracaoMinuto\" = {15} WHERE \"Id\" = {seeded.ServiceId}");
        Assert.Equal(15, await ReadServiceDurationAsync(context, seeded.ServiceId));
        Assert.Equal(120, await ReadAppointmentDurationAsync(context, seeded.AppointmentId));
        Assert.Equal(40m, await ReadAppointmentPriceAsync(context, seeded.AppointmentId));

        await using var transaction = await context.Database.BeginTransactionAsync();
        int? nullDuration = null;
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Agendamentos\" SET \"DuracaoAgendadaMinutos\" = {nullDuration} WHERE \"Id\" = {seeded.AppointmentId}");
        Assert.Null(await ReadAppointmentDurationAsync(context, seeded.AppointmentId));
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE \"Agendamentos\" SET \"DuracaoAgendadaMinutos\" = {120} WHERE \"Id\" = {seeded.AppointmentId}");

        foreach (var invalidDuration in new[] { 0, -1, 481 })
        {
            var savepoint = $"invalid_duration_{invalidDuration.ToString().Replace('-', 'n')}";
            await transaction.CreateSavepointAsync(savepoint);
            var exception = await Assert.ThrowsAsync<PostgresException>(() =>
                context.Database.ExecuteSqlInterpolatedAsync(
                    $"UPDATE \"Agendamentos\" SET \"DuracaoAgendadaMinutos\" = {invalidDuration} WHERE \"Id\" = {seeded.AppointmentId}"));
            Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
            await transaction.RollbackToSavepointAsync(savepoint);
            Assert.Equal(120, await ReadAppointmentDurationAsync(context, seeded.AppointmentId));
        }

        await transaction.RollbackAsync();
    }

    [PostgresFact]
    public async Task Migration_DeveFalharAtomicamente_QuandoDuracaoLegadaNaoPermitirBackfillValido()
    {
        await using var scenario = await AgendaPostgresScenario.CriarAsync(migrar: false);
        await using var context = scenario.CriarContexto();
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PriceSnapshotMigration);
        await SeedLegacyAppointmentAsync(context, serviceDuration: 0);
        var historyBefore = (await context.Database.GetAppliedMigrationsAsync()).ToArray();

        var exception = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync());

        Assert.Equal(PostgresErrorCodes.CheckViolation, exception.SqlState);
        Assert.False((await ReadDurationColumnAsync(context, scenario.Schema)).Exists);
        Assert.Equal(historyBefore, (await context.Database.GetAppliedMigrationsAsync()).ToArray());
    }

    private static async Task<SeededIds> SeedLegacyAppointmentAsync(
        AppDbContext context,
        int serviceDuration)
    {
        var clientId = Guid.NewGuid();
        var barberId = Guid.NewGuid();
        var serviceId = Guid.NewGuid();
        var appointmentId = Guid.NewGuid();
        var createdAt = new DateTime(2030, 1, 7, 12, 0, 0, DateTimeKind.Utc);
        var appointmentTime = new DateTime(2030, 1, 7, 13, 0, 0, DateTimeKind.Utc);
        const string clientName = "ONLY-FOR-TESTS-CLIENT";
        const string barberName = "ONLY-FOR-TESTS-BARBER";
        const string serviceName = "ONLY-FOR-TESTS-SERVICE";
        const string clientPhone = "11999990000";
        const string barberPhone = "11999990001";
        const string pendingStatus = "Pendente";
        var clientEmail = $"{clientId:N}@example.test";

        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Clientes" ("Id", "Nome", "Email", "Telefone", "CridoEm")
            VALUES ({clientId}, {clientName}, {clientEmail}, {clientPhone}, {createdAt})
            """);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Barbeiros" ("Id", "Nome", "Telefone", "Ativo", "CridoEm")
            VALUES ({barberId}, {barberName}, {barberPhone}, {true}, {createdAt})
            """);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Servicos"
                ("Id", "Nome", "Preco", "DuracaoMinuto", "Ativo", "CridoEm")
            VALUES ({serviceId}, {serviceName}, {40m}, {serviceDuration}, {true}, {createdAt})
            """);
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "Agendamentos"
                ("Id", "ClienteId", "BarbeiroId", "ServicoId", "DataHora", "Status", "CridoEm", "PrecoAgendado")
            VALUES ({appointmentId}, {clientId}, {barberId}, {serviceId}, {appointmentTime}, {pendingStatus}, {createdAt}, {40m})
            """);

        return new SeededIds(serviceId, appointmentId);
    }

    private static async Task<ColumnMetadata> ReadDurationColumnAsync(
        AppDbContext context,
        string schema)
    {
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandTimeout = 10;
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
            SELECT data_type, is_nullable, column_default
            FROM information_schema.columns
            WHERE table_schema = @schema
              AND table_name = 'Agendamentos'
              AND column_name = 'DuracaoAgendadaMinutos'
            """;
        command.Parameters.Add(new NpgsqlParameter("schema", schema));
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync())
        {
            return new ColumnMetadata(false, null, null, null);
        }

        return new ColumnMetadata(
            true,
            reader.GetString(0),
            reader.GetString(1),
            reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    private static async Task<int?> ReadAppointmentDurationAsync(
        AppDbContext context,
        Guid appointmentId)
    {
        await context.Database.OpenConnectionAsync();
        await using var command = context.Database.GetDbConnection().CreateCommand();
        command.CommandTimeout = 10;
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
            SELECT "DuracaoAgendadaMinutos"
            FROM "Agendamentos"
            WHERE "Id" = @appointmentId
            """;
        command.Parameters.Add(new NpgsqlParameter("appointmentId", appointmentId));
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? null : Convert.ToInt32(value);
    }

    private static async Task<decimal?> ReadAppointmentPriceAsync(
        AppDbContext context,
        Guid appointmentId)
    {
        return await context.Agendamentos
            .Where(appointment => appointment.Id == appointmentId)
            .Select(appointment => appointment.PrecoAgendado)
            .SingleAsync();
    }

    private static async Task<int> ReadServiceDurationAsync(
        AppDbContext context,
        Guid serviceId)
    {
        return await context.Servicos
            .Where(service => service.Id == serviceId)
            .Select(service => service.DuracaoMinuto)
            .SingleAsync();
    }

    private sealed record SeededIds(Guid ServiceId, Guid AppointmentId);

    private sealed record ColumnMetadata(
        bool Exists,
        string? DataType,
        string? IsNullable,
        string? DefaultValue);

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(
                Environment.GetEnvironmentVariable("BARBERAPP_TEST_POSTGRES")))
            {
                Skip = "Defina BARBERAPP_TEST_POSTGRES para o banco isolado WSL; nunca use o banco real.";
            }
        }
    }
}
