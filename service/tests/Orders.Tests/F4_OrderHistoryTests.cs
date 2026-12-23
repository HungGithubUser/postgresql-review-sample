using System.Diagnostics;
using Orders.Api.Services;
using Xunit;

namespace Orders.Tests;

public class F4_OrderHistoryTests
{
    [Fact]
    public async Task My_orders_page_does_not_read_the_whole_orders_table()
    {
        await using var db = TestDb.NewContext();
        var service = new OrderService(db);
        await service.LatestForCustomerAsync(1); // warm up the connection and the EF model

        var timings = new List<double>();
        for (var i = 1; i <= 20; i++)
        {
            var clock = Stopwatch.StartNew();
            var orders = await service.LatestForCustomerAsync(i * 997);
            timings.Add(clock.Elapsed.TotalMilliseconds);
            Assert.NotEmpty(orders);
        }
        timings.Sort();
        var medianMs = Math.Round((timings[9] + timings[10]) / 2, 1);

        var plan = await TestDb.LinesAsync(
            "EXPLAIN SELECT o.id, o.status, o.total_cents, o.created_at FROM orders AS o WHERE o.customer_id = 4242 ORDER BY o.created_at DESC LIMIT 20");
        var readsWholeTable = plan.Any(l => l.Contains("Seq Scan on orders"));
        TestDb.Record("F4", new { medianMs, slowestMs = Math.Round(timings[^1], 1), readsWholeTable });

        Assert.False(readsWholeTable, string.Join("\n", plan));
        Assert.True(medianMs < 15, $"median {medianMs} ms");
    }
}
