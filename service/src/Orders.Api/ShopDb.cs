using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;

namespace Orders.Api;

public class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<StockReservation> StockReservations => Set<StockReservation>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Customer>().ToTable("customers");
        b.Entity<Product>().ToTable("products");
        b.Entity<Order>().ToTable("orders").HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.OrderId);
        b.Entity<OrderLine>().ToTable("order_lines");
        b.Entity<StockReservation>().ToTable("stock_reservations");
        b.Entity<OutboxMessage>().ToTable("outbox_messages");

        // The schema is owned by the SQL migrations in Db/migrations. Columns are snake_case.
        foreach (var entity in b.Model.GetEntityTypes())
            foreach (var property in entity.GetProperties())
                property.SetColumnName(Regex.Replace(property.Name, "(?<=[a-z0-9])([A-Z])", "_$1").ToLowerInvariant());
    }
}
