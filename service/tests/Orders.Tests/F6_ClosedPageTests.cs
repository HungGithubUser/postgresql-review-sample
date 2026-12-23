using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Orders.Api.Services;
using Xunit;

namespace Orders.Tests;

public class F6_ClosedPageTests
{
    /// <summary>The provider charges when the request arrives, and answers one second later.</summary>
    private sealed class SlowGateway : IPaymentGateway
    {
        public readonly ConcurrentBag<long> Charged = new();

        public async Task<string> ChargeAsync(long orderId, long amountCents, CancellationToken ct)
        {
            Charged.Add(orderId);
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
            return $"sim-{orderId}";
        }
    }

    [Fact]
    public async Task A_customer_who_closes_the_page_during_the_charge_still_gets_a_paid_order()
    {
        const int customers = 10;
        var firstId = await TestDb.ScalarAsync<long>(
            $"WITH ins AS (INSERT INTO orders (customer_id, status, total_cents) SELECT 1, 'pending', 2500 FROM generate_series(1, {customers}) RETURNING id) SELECT min(id) FROM ins");
        var gateway = new SlowGateway();

        await using var service = new ServiceHost(s => s.AddSingleton<IPaymentGateway>(gateway));
        service.UseKestrel(0); // a real web server on a free port, so closing the page closes a real connection
        service.StartServer();
        using var browser = service.CreateClient();
        using var page = new CancellationTokenSource();

        var requests = Enumerable.Range(0, customers).Select(i => browser.PostAsync($"/orders/{firstId + i}/pay", null, page.Token)).ToArray();
        for (var i = 0; i < 100 && gateway.Charged.Count < customers; i++) await Task.Delay(50);
        page.Cancel();
        var answered = 0;
        foreach (var request in requests)
        {
            try { (await request).Dispose(); answered++; }
            catch (OperationCanceledException) { }
        }
        await Task.Delay(TimeSpan.FromSeconds(3)); // the provider has answered by now

        var charged = gateway.Charged.Count;
        var paid = await TestDb.ScalarAsync<long>($"SELECT count(*) FROM orders WHERE id >= {firstId} AND id < {firstId + customers} AND status = 'paid'");
        TestDb.Record("F6", new { customers, answeredBeforeClosing = answered, charged, markedPaid = paid, chargedNotPaid = charged - paid });

        Assert.Equal(customers, charged);
        Assert.Equal(0, answered);
        Assert.Equal(customers, paid);
    }
}
