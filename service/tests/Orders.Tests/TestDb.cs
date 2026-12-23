using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Orders.Api;
using Xunit;

// These tests measure timing and contention on one database, so they run one at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Orders.Tests;

public static class TestDb
{
    /// <summary>Same settings as the service's appsettings.json, including the pool size of 20.</summary>
    public static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("ORDERS_DB")
        ?? "Host=127.0.0.1;Port=55439;Database=orders;Username=orders;Password=local_sample_only;Maximum Pool Size=20";

    private static readonly DbContextOptions<ShopDb> Options =
        new DbContextOptionsBuilder<ShopDb>().UseNpgsql(ConnectionString).Options;

    /// <summary>A new context, as each web request or worker run gets its own.</summary>
    public static ShopDb NewContext() => new(Options);

    public static async Task<T> ScalarAsync<T>(string sql)
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        return (T)(await cmd.ExecuteScalarAsync())!;
    }

    public static async Task<List<string>> LinesAsync(string sql)
    {
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, conn);
        await using var reader = await cmd.ExecuteReaderAsync();
        var lines = new List<string>();
        while (await reader.ReadAsync()) lines.Add(reader.GetString(0));
        return lines;
    }

    /// <summary>Appends one measurement to the file named by EVIDENCE_FILE, so runs can be compared.</summary>
    public static void Record(string finding, object measurement)
    {
        var line = JsonSerializer.Serialize(new { finding, measurement });
        Console.WriteLine(line);
        var file = Environment.GetEnvironmentVariable("EVIDENCE_FILE");
        if (!string.IsNullOrEmpty(file)) File.AppendAllText(file, line + "\n");
    }
}
