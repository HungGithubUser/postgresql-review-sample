using System.Diagnostics;
using Orders.Api.Services;
using Xunit;

namespace Orders.Tests;

public class F2_PoolExhaustionTests
{
    [Fact]
    public async Task A_slow_payment_provider_does_not_use_up_the_connection_pool()
    {
        const int checkouts = 120;          // people paying at the same moment
        var providerDelay = TimeSpan.FromSeconds(4); // a slow day at the payment provider

        var firstId = await TestDb.ScalarAsync<long>(
            $"WITH ins AS (INSERT INTO orders (customer_id, status, total_cents) SELECT 1, 'pending', 2500 FROM generate_series(1, {checkouts}) RETURNING id) SELECT min(id) FROM ins");
        var gateway = new SimulatedPaymentGateway(providerDelay);

        var clock = Stopwatch.StartNew();
        var results = await Task.WhenAll(Enumerable.Range(0, checkouts).Select(i => Task.Run(async () =>
        {
            try
            {
                await using var db = TestDb.NewContext();
                await new CheckoutService(db, gateway).PayAsync(firstId + i);
                return null;
            }
            catch (Exception e)
            {
                for (var x = e; x is not null; x = x.InnerException)
                    if (x is Npgsql.NpgsqlException) return x.Message;
                return e.Message;
            }
        })));
        clock.Stop();

        var failed = results.Count(r => r is not null);
        var paid = await TestDb.ScalarAsync<long>($"SELECT count(*) FROM orders WHERE id >= {firstId} AND id < {firstId + checkouts} AND status = 'paid'");
        TestDb.Record("F2", new { checkouts, poolSize = 20, providerDelaySeconds = 4, failed, paid, seconds = Math.Round(clock.Elapsed.TotalSeconds, 1), firstError = results.FirstOrDefault(r => r is not null) });

        Assert.Equal(0, failed);
        Assert.Equal(checkouts, paid);
    }
}
