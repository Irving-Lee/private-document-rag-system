namespace PrivateRag.Evaluation;

using Npgsql;

/// <summary>Creates the evaluation database when missing and resets it to an empty public schema with pgvector.</summary>
public static class EvalDatabase
{
    public const string DefaultConnection =
        "Host=localhost;Port=5433;Database=private_rag_eval;Username=appuser;Password=apppassword";

    public static string Resolve(string? fromOptions) =>
        fromOptions
        ?? Environment.GetEnvironmentVariable("PRIVATERAG_EVAL_CONNECTION")
        ?? DefaultConnection;

    public static async Task ResetAsync(string connectionString, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var database = builder.Database ?? throw new ArgumentException("The connection string needs a Database.");
        var maintenance = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres", Pooling = false };

        await using (var admin = new NpgsqlConnection(maintenance.ConnectionString))
        {
            await admin.OpenAsync(cancellationToken);
            await using var exists = new NpgsqlCommand("select 1 from pg_database where datname = @name", admin);
            exists.Parameters.AddWithValue("name", database);
            if (await exists.ExecuteScalarAsync(cancellationToken) is null)
            {
                await using var create = new NpgsqlCommand($"create database \"{database.Replace("\"", "\"\"", StringComparison.Ordinal)}\"", admin);
                await create.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        foreach (var sql in new[]
        {
            "drop schema public cascade",
            "create schema public",
            "create extension if not exists vector",
        })
        {
            try
            {
                await using var command = new NpgsqlCommand(sql, connection);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (PostgresException exception)
            {
                // The docker-compose user is a superuser; other databases may need: ALTER USER <user> CREATEDB SUPERUSER;
                throw new InvalidOperationException($"'{sql}' failed: {exception.MessageText} (the database user needs CREATEDB and SUPERUSER, as in docker-compose.yml)", exception);
            }
        }
    }
}
