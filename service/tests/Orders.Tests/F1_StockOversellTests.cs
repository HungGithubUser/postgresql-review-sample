using Orders.Api.Services;
using Xunit;

namespace Orders.Tests;

public class F1_StockOversellTests
{
    [Fact]
    public async Task Twenty_buyers_cannot_reserve_more_than_the_ten_units_in_stock()
    {
        const int stock = 10, buyers = 20;
        var productId = await TestDb.ScalarAsync<long>(
            $"INSERT INTO products (sku, name, price_cents, stock) VALUES ('TEST-' || gen_random_uuid(), 'Test product', 1000, {stock}) RETURNING id");

        var start = new TaskCompletionSource();
        var attempts = Enumerable.Range(0, buyers).Select(_ => Task.Run(async () =>
        {
            await start.Task;
            await using var db = TestDb.NewContext();
            return await new StockService(db).ReserveAsync(productId, 1);
        })).ToArray();
        start.SetResult();
        var confirmed = (await Task.WhenAll(attempts)).Count(ok => ok);

        var stockLeft = await TestDb.ScalarAsync<int>($"SELECT stock FROM products WHERE id = {productId}");
        TestDb.Record("F1", new { stock, buyers, confirmed, oversold = Math.Max(0, confirmed - stock), stockLeft });

        Assert.Equal(stock, confirmed);
        Assert.Equal(0, stockLeft);
    }
}
