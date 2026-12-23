using System.Collections.Concurrent;
using Orders.Api;
using Orders.Api.Services;
using Xunit;

namespace Orders.Tests;

public class F3_DuplicateMessageTests
{
    private sealed class RecordingSender : IMessageSender
    {
        public readonly ConcurrentBag<long> Sent = new();

        public async Task SendAsync(OutboxMessage message, CancellationToken ct)
        {
            await Task.Delay(2, ct); // a fast mail or webhook call
            Sent.Add(message.Id);
        }
    }

    [Fact]
    public async Task Two_instances_of_the_worker_send_each_message_once()
    {
        const int messages = 200;
        await TestDb.ScalarAsync<long>("WITH u AS (UPDATE outbox_messages SET sent_at = now() WHERE sent_at IS NULL RETURNING 1) SELECT count(*) FROM u");
        await TestDb.ScalarAsync<long>(
            $"WITH ins AS (INSERT INTO outbox_messages (order_id, kind, payload) SELECT g, 'order-confirmation', '{{}}' FROM generate_series(1, {messages}) g RETURNING 1) SELECT count(*) FROM ins");

        var sender = new RecordingSender();
        var start = new TaskCompletionSource();
        async Task RunInstance()
        {
            await start.Task;
            while (true)
            {
                await using var db = TestDb.NewContext();
                if (await new ShipmentWorker(db, sender).ProcessBatchAsync(20) == 0) break;
            }
        }
        var instances = new[] { Task.Run(RunInstance), Task.Run(RunInstance) };
        start.SetResult();
        await Task.WhenAll(instances);

        var sends = sender.Sent.Count;
        var distinct = sender.Sent.Distinct().Count();
        TestDb.Record("F3", new { messages, instances = 2, sends, sentTwice = sends - distinct, neverSent = messages - distinct });

        Assert.Equal(messages, distinct);
        Assert.Equal(messages, sends);
    }
}
