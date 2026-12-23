using Microsoft.EntityFrameworkCore;
using Orders.Api;
using Orders.Api.Db;
using Orders.Api.Services;

var builder = WebApplication.CreateBuilder(args);
var connectionString = Environment.GetEnvironmentVariable("ORDERS_DB")
    ?? builder.Configuration.GetConnectionString("Orders")
    ?? throw new InvalidOperationException("No connection string.");

// "dotnet run -- migrate" and "dotnet run -- seed" prepare the database and exit.
if (args.Contains("migrate")) { await Migrator.MigrateAsync(connectionString); return; }
if (args.Contains("seed")) { await Migrator.SeedAsync(connectionString); return; }

builder.Services.AddDbContext<ShopDb>(o => o.UseNpgsql(connectionString));
builder.Services.AddScoped<StockService>();
builder.Services.AddScoped<CheckoutService>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<ShipmentWorker>();
builder.Services.AddSingleton<IMessageSender, LogMessageSender>();
builder.Services.AddSingleton<IPaymentGateway>(new SimulatedPaymentGateway(
    TimeSpan.FromMilliseconds(builder.Configuration.GetValue("Payment:SimulatedDelayMs", 300))));
builder.Services.AddHostedService<OutboxPump>();

var app = builder.Build();

app.MapPost("/orders", async (CreateOrderRequest r, OrderService s, CancellationToken ct) =>
    Results.Ok(new { id = await s.CreateAsync(r.CustomerId, r.Lines, ct) }));
app.MapPost("/orders/{id:long}/pay", async (long id, CheckoutService s, CancellationToken ct) =>
    await s.PayAsync(id, ct) ? Results.Ok() : Results.Conflict());
app.MapPost("/products/{id:long}/reserve", async (long id, int quantity, StockService s, CancellationToken ct) =>
    await s.ReserveAsync(id, quantity, ct) ? Results.Ok() : Results.Conflict("out of stock"));
app.MapGet("/customers/{id:long}/orders", (long id, OrderService s, CancellationToken ct) =>
    s.LatestForCustomerAsync(id, 20, ct));

app.Run();

public record CreateOrderRequest(long CustomerId, List<NewOrderLine> Lines);

/// <summary>Sends pending customer messages every two seconds. Every running instance has one.</summary>
public class OutboxPump(IServiceScopeFactory scopes) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            using (var scope = scopes.CreateScope())
            {
                var worker = scope.ServiceProvider.GetRequiredService<ShipmentWorker>();
                while (await worker.ProcessBatchAsync(20, stoppingToken) > 0) { }
            }
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
        }
    }
}
