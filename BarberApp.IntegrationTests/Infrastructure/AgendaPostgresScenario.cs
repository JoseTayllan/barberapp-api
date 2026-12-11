using System.Text.RegularExpressions;
using BarberApp.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace BarberApp.IntegrationTests.Infrastructure;

internal sealed class AgendaPostgresScenario : IAsyncDisposable
{
    private const string EnvironmentVariableName = "BARBERAPP_TEST_POSTGRES";
    private const string ExpectedHost = "/var/run/postgresql";
    private const string DatabasePrefix = "barberapp_test_";
    private const string SchemaPrefix = "barberapp_test_agenda_";
    private static readonly Regex SafeSchemaPattern = new(
        "^barberapp_test_agenda_[0-9a-f]{32}$",
        RegexOptions.CultureInvariant);

    private readonly string _maintenanceConnectionString;
    private bool _schemaCreated;
    private bool _disposed;

    private AgendaPostgresScenario(
        string connectionString,
        string maintenanceConnectionString,
        string schema)
    {
        ConnectionString = connectionString;
        _maintenanceConnectionString = maintenanceConnectionString;
        Schema = schema;
    }

    public string ConnectionString { get; }
    public string Schema { get; }

    public static async Task<AgendaPostgresScenario> CriarAsync(bool migrar = true)
    {
        var rawConnectionString = Environment.GetEnvironmentVariable(EnvironmentVariableName);
        if (string.IsNullOrWhiteSpace(rawConnectionString))
        {
            throw new InvalidOperationException(
                $"Defina {EnvironmentVariableName} somente para o PostgreSQL isolado de testes.");
        }

        NpgsqlConnectionStringBuilder source;
        try
        {
            source = new NpgsqlConnectionStringBuilder(rawConnectionString);
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException(
                $"{EnvironmentVariableName} não contém uma connection string PostgreSQL válida.",
                exception);
        }

        if (!string.Equals(source.Host, ExpectedHost, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(source.Database) ||
            !source.Database.StartsWith(DatabasePrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"{EnvironmentVariableName} deve apontar para Host={ExpectedHost} e Database com prefixo {DatabasePrefix}.");
        }

        var schema = $"{SchemaPrefix}{Guid.NewGuid():N}";
        EnsureSafeGeneratedSchema(schema);

        var maintenance = new NpgsqlConnectionStringBuilder(source.ConnectionString)
        {
            SearchPath = string.Empty,
            Options = string.Empty,
            Pooling = false,
            CommandTimeout = 10
        };
        var isolated = new NpgsqlConnectionStringBuilder(source.ConnectionString)
        {
            SearchPath = schema,
            Options = string.Empty,
            Pooling = false,
            CommandTimeout = 10
        };
        var scenario = new AgendaPostgresScenario(
            isolated.ConnectionString,
            maintenance.ConnectionString,
            schema);

        try
        {
            await scenario.CreateSchemaAsync();
            if (migrar)
            {
                await using var context = scenario.CriarContexto();
                await context.Database.MigrateAsync();
            }

            return scenario;
        }
        catch
        {
            await scenario.DisposeAsync();
            throw;
        }
    }

    public AppDbContext CriarContexto(params IInterceptor[] interceptors)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(
                ConnectionString,
                postgres =>
                {
                    postgres.CommandTimeout(10);
                    postgres.MigrationsHistoryTable("__EFMigrationsHistory", Schema);
                });

        if (interceptors.Length > 0)
        {
            options.AddInterceptors(interceptors);
        }

        return new AppDbContext(options.Options);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        if (!_schemaCreated)
        {
            _disposed = true;
            return;
        }

        EnsureSafeGeneratedSchema(Schema);
        await using var connection = new NpgsqlConnection(_maintenanceConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 10;
        command.CommandText = $"DROP SCHEMA {QuoteIdentifier(Schema)} CASCADE";
        await command.ExecuteNonQueryAsync();
        _schemaCreated = false;
        _disposed = true;
    }

    private async Task CreateSchemaAsync()
    {
        EnsureSafeGeneratedSchema(Schema);
        await using var connection = new NpgsqlConnection(_maintenanceConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 10;
        command.CommandText = $"CREATE SCHEMA {QuoteIdentifier(Schema)}";
        await command.ExecuteNonQueryAsync();
        _schemaCreated = true;
    }

    private static void EnsureSafeGeneratedSchema(string schema)
    {
        if (!SafeSchemaPattern.IsMatch(schema))
        {
            throw new InvalidOperationException(
                "O cleanup recusou um schema que não pertence ao cenário isolado de agenda.");
        }
    }

    private static string QuoteIdentifier(string identifier)
    {
        using var builder = new NpgsqlCommandBuilder();
        return builder.QuoteIdentifier(identifier);
    }
}
