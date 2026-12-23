using Microsoft.EntityFrameworkCore;

namespace Orders.Api.Services;

public class StockService(ShopDb db)
{
    /// <summary>Reserves stock for a buyer. Returns false when there is not enough left.</summary>
    public async Task<bool> ReserveAsync(long productId, int quantity, CancellationToken ct = default)
    {
        var product = await db.Products.SingleAsync(p => p.Id == productId, ct);
        if (product.Stock < quantity) return false;

        product.Stock -= quantity;
        db.StockReservations.Add(new StockReservation { ProductId = productId, Quantity = quantity, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(ct);
        return true;
    }
}
