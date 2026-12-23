using Microsoft.EntityFrameworkCore;

namespace Orders.Api.Services;

public record NewOrderLine(long ProductId, int Quantity, int UnitPriceCents);
public record OrderSummary(long Id, string Status, long TotalCents, DateTime CreatedAt);

public class OrderService(ShopDb db)
{
    /// <summary>Saves the order, its lines and the confirmation message in one transaction.</summary>
    public async Task<long> CreateAsync(long customerId, IReadOnlyList<NewOrderLine> lines, CancellationToken ct = default)
    {
        var order = new Order
        {
            CustomerId = customerId,
            Status = "pending",
            CreatedAt = DateTime.UtcNow,
            TotalCents = lines.Sum(l => (long)l.Quantity * l.UnitPriceCents),
            Lines = lines.Select(l => new OrderLine { ProductId = l.ProductId, Quantity = l.Quantity, UnitPriceCents = l.UnitPriceCents }).ToList(),
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        db.OutboxMessages.Add(new OutboxMessage { OrderId = order.Id, Kind = "order-confirmation", Payload = $"{{\"orderId\":{order.Id}}}", CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return order.Id;
    }

    /// <summary>The customer's latest orders, newest first. Shown on the "my orders" page.</summary>
    public Task<List<OrderSummary>> LatestForCustomerAsync(long customerId, int take = 20, CancellationToken ct = default) =>
        db.Orders.AsNoTracking()
            .Where(o => o.CustomerId == customerId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(take)
            .Select(o => new OrderSummary(o.Id, o.Status, o.TotalCents, o.CreatedAt))
            .ToListAsync(ct);
}
