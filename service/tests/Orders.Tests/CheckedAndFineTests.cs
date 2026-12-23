using Orders.Api.Services;
using Xunit;

namespace Orders.Tests;

/// <summary>Things that were checked and are fine. These pass before and after the fixes.</summary>
public class CheckedAndFineTests
{
    [Fact]
    public async Task An_order_that_fails_half_way_leaves_nothing_behind()
    {
        var before = await TestDb.ScalarAsync<long>("SELECT (SELECT count(*) FROM orders WHERE customer_id = 2) + (SELECT count(*) FROM outbox_messages WHERE sent_at IS NULL)");

        await using var db = TestDb.NewContext();
        var lines = new[] { new NewOrderLine(1, 1, 1000), new NewOrderLine(-1, 1, 1000) }; // the second product does not exist
        await Assert.ThrowsAnyAsync<Exception>(() => new OrderService(db).CreateAsync(2, lines));

        var after = await TestDb.ScalarAsync<long>("SELECT (SELECT count(*) FROM orders WHERE customer_id = 2) + (SELECT count(*) FROM outbox_messages WHERE sent_at IS NULL)");
        Assert.Equal(before, after);
    }

    [Theory]
    [InlineData("SELECT * FROM orders WHERE id = 1234567")]
    [InlineData("SELECT * FROM order_lines WHERE order_id = 1234567")]
    [InlineData("SELECT * FROM outbox_messages WHERE sent_at IS NULL ORDER BY id LIMIT 20")]
    public async Task Other_frequent_queries_use_an_index(string sql)
    {
        var plan = await TestDb.LinesAsync("EXPLAIN " + sql);
        Assert.DoesNotContain(plan, l => l.Contains("Seq Scan"));
    }

    [Fact]
    public async Task Stock_cannot_go_below_zero_in_the_database()
    {
        var constraints = await TestDb.ScalarAsync<long>(
            "SELECT count(*) FROM pg_constraint WHERE conrelid = 'products'::regclass AND contype = 'c' AND pg_get_constraintdef(oid) LIKE '%stock >= 0%'");
        Assert.Equal(1, constraints);
    }
}
