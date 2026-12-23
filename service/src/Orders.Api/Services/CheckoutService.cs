using Microsoft.EntityFrameworkCore;

namespace Orders.Api.Services;

public interface IPaymentGateway
{
    /// <summary>Charges the customer at the payment provider. A network call that can be slow.</summary>
    Task<string> ChargeAsync(long orderId, long amountCents, CancellationToken ct);
}

/// <summary>Stand-in for a real payment provider: waits, then returns a reference.</summary>
public class SimulatedPaymentGateway(TimeSpan delay) : IPaymentGateway
{
    public async Task<string> ChargeAsync(long orderId, long amountCents, CancellationToken ct)
    {
        await Task.Delay(delay, ct);
        return $"sim-{orderId}";
    }
}

public class CheckoutService(ShopDb db, IPaymentGateway gateway)
{
    /// <summary>Charges a pending order and marks it paid. Returns false when it was not pending.</summary>
    public async Task<bool> PayAsync(long orderId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var order = await db.Orders.SingleAsync(o => o.Id == orderId, ct);
        if (order.Status != "pending") return false;

        var reference = await gateway.ChargeAsync(order.Id, order.TotalCents, ct);

        order.Status = "paid";
        order.PaidAt = DateTime.UtcNow;
        order.PaymentReference = reference;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}
