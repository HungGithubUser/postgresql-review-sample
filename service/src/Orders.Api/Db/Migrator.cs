using Npgsql;

namespace Orders.Api.Db;

/// <summary>Runs the .sql files in Db/migrations in name order, once each.</summary>
public static class Migrator
{
    public static async Task<int> MigrateAsync(string connectionString)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await Exec(conn, "CREATE TABLE IF NOT EXISTS schema_migrations (name text PRIMARY KEY, applied_at timestamptz NOT NULL DEFAULT now())");

        var dir = Path.Combine(AppContext.BaseDirectory, "Db", "migrations");
        var applied = 0;
        foreach (var file in Directory.GetFiles(dir, "*.sql").OrderBy(f => f, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(file);
            await using (var check = new NpgsqlCommand("SELECT 1 FROM schema_migrations WHERE name = @n", conn))
            {
                check.Parameters.AddWithValue("n", name);
                if (await check.ExecuteScalarAsync() is not null) continue;
            }

            var sql = await File.ReadAllTextAsync(file);
            // CREATE INDEX CONCURRENTLY cannot run inside a transaction.
            if (sql.StartsWith("-- no-transaction", StringComparison.Ordinal))
            {
                // No time limit: a build stopped halfway leaves an invalid index.
                await Exec(conn, sql, timeoutSeconds: 0);
            }
            else
            {
                await using var tx = await conn.BeginTransactionAsync();
                await Exec(conn, sql);
                await tx.CommitAsync();
            }

            await using var mark = new NpgsqlCommand("INSERT INTO schema_migrations (name) VALUES (@n)", conn);
            mark.Parameters.AddWithValue("n", name);
            await mark.ExecuteNonQueryAsync();
            Console.WriteLine($"applied {name}");
            applied++;
        }
        return applied;
    }

    public static async Task SeedAsync(string connectionString)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using (var check = new NpgsqlCommand("SELECT count(*) FROM customers", conn))
        {
            if ((long)(await check.ExecuteScalarAsync())! > 0)
            {
                Console.WriteLine("already seeded");
                return;
            }
        }
        var sql = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Db", "seed.sql"));
        await Exec(conn, sql);
        await Exec(conn, "VACUUM ANALYZE");
        Console.WriteLine("seeded");
    }

    private static async Task Exec(NpgsqlConnection conn, string sql, int timeoutSeconds = 600)
    {
        await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = timeoutSeconds };
        await cmd.ExecuteNonQueryAsync();
    }
}
