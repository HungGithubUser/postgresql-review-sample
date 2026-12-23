using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Orders.Api;
using Orders.Api.Services;
using Xunit;

namespace Orders.Tests;

public class F5_FailedSendTests
{
    private const int Messages = 20;
    private const int Starts = 3; // the first start and two restarts, as a container platform would do

    private sealed class RecordingSender(Func<OutboxMessage, Task> beforeSend) : IMessageSender
    {
        public readonly ConcurrentBag<long> Sent = new();
        public TaskCompletionSource ServiceStarted = new();

        public async Task SendAsync(OutboxMessage message, CancellationToken ct)
        {
            await ServiceStarted.Task;
            await beforeSend(message);
            Sent.Add(message.OrderId);
        }
    }

    [Fact]
    public async Task One_message_that_cannot_be_sent_does_not_stop_the_service_or_repeat_the_others()
    {
        const int badOrder = 10; // the mail provider refuses this address every time
        await QueueMessagesAsync();
        var refused = 0;
        var sender = new RecordingSender(m =>
        {
            if (m.OrderId != badOrder) return Task.CompletedTask;
            Interlocked.Increment(ref refused);
            throw new InvalidOperationException("address refused");
        });

        var stops = await RunServiceAsync(sender);

        var sends = sender.Sent.Count;
        var distinct = sender.Sent.Distinct().Count();
        TestDb.Record("F5a", new { messages = Messages, refusedMessages = 1, starts = Starts, serviceStops = stops, sends, repeatedSends = sends - distinct, neverSent = Messages - 1 - distinct, refused });

        Assert.Equal(0, stops);
        Assert.Equal(Messages - 1, distinct);
        Assert.Equal(Messages - 1, sends);
    }

    [Fact]
    public async Task A_lost_database_connection_does_not_stop_the_service_or_repeat_the_batch()
    {
        await QueueMessagesAsync();
        var lost = 0;
        var sender = new RecordingSender(async m =>
        {
            if (m.OrderId == 10 && Interlocked.Exchange(ref lost, 1) == 0) await DropAllOtherConnectionsAsync();
        });

        var stops = await RunServiceAsync(sender);
        NpgsqlConnection.ClearAllPools(); // the other tests get fresh connections

        var sends = sender.Sent.Count;
        var distinct = sender.Sent.Distinct().Count();
        TestDb.Record("F5b", new { messages = Messages, starts = Starts, serviceStops = stops, sends, repeatedSends = sends - distinct, neverSent = Messages - distinct });

        Assert.Equal(0, stops);
        Assert.Equal(Messages, distinct);
        Assert.InRange(sends, Messages, Messages + 1); // only the message being sent at that moment may repeat
    }

    private static async Task QueueMessagesAsync()
    {
        await TestDb.ScalarAsync<long>("WITH u AS (UPDATE outbox_messages SET sent_at = now() WHERE sent_at IS NULL RETURNING 1) SELECT count(*) FROM u");
        await TestDb.ScalarAsync<long>(
            $"WITH ins AS (INSERT INTO outbox_messages (order_id, kind, payload) SELECT g, 'order-confirmation', '{{}}' FROM generate_series(1, {Messages}) g RETURNING 1) SELECT count(*) FROM ins");
    }

    /// <summary>Starts the whole service three times. Returns how often it stopped by itself.</summary>
    private static async Task<int> RunServiceAsync(RecordingSender sender)
    {
        var stops = 0;
        for (var i = 0; i < Starts; i++)
        {
            sender.ServiceStarted = new();
            await using var service = new ServiceHost(s => s.AddSingleton<IMessageSender>(sender));
            _ = service.Services; // starts the service
            sender.ServiceStarted.SetResult();
            if (await service.StopsByItselfWithinAsync(TimeSpan.FromSeconds(5))) stops++;
        }
        return stops;
    }

    /// <summary>What a database restart or a failover does to the open connections.</summary>
    private static async Task DropAllOtherConnectionsAsync()
    {
        await using var conn = new NpgsqlConnection(TestDb.ConnectionString + ";Pooling=false");
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid()", conn);
        await cmd.ExecuteScalarAsync();
    }
}
