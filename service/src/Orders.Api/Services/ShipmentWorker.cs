using Microsoft.EntityFrameworkCore;

namespace Orders.Api.Services;

public interface IMessageSender
{
    /// <summary>Sends one customer message, for example an order confirmation.</summary>
    Task SendAsync(OutboxMessage message, CancellationToken ct);
}

public class LogMessageSender(ILogger<LogMessageSender> log) : IMessageSender
{
    public Task SendAsync(OutboxMessage message, CancellationToken ct)
    {
        log.LogInformation("sent {Kind} for order {OrderId}", message.Kind, message.OrderId);
        return Task.CompletedTask;
    }
}

public class ShipmentWorker(ShopDb db, IMessageSender sender)
{
    /// <summary>Sends up to batchSize pending messages. Returns how many it sent.</summary>
    public async Task<int> ProcessBatchAsync(int batchSize, CancellationToken ct = default)
    {
        var batch = await db.OutboxMessages
            .Where(m => m.SentAt == null)
            .OrderBy(m => m.Id)
            .Take(batchSize)
            .ToListAsync(ct);

        foreach (var message in batch)
        {
            await sender.SendAsync(message, ct);
            message.SentAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        return batch.Count;
    }
}
