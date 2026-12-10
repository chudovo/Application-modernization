using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Shop.Attempt;

public sealed class CustomerRow
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Country { get; set; } = "";
    public string Status { get; set; } = "";
    public decimal CreditLimit { get; set; }
    public decimal? DiscountPercent { get; set; }
}

public sealed class ProductRow
{
    public int Id { get; set; }
    public string Sku { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal UnitPrice { get; set; }
    public decimal TaxPercent { get; set; }
    public int Stock { get; set; }
}

public sealed class OrderRow
{
    public int Id { get; set; }
    public string Number { get; set; } = "";
    public int CustomerId { get; set; }
    public string? Reference { get; set; }
    public string Status { get; set; } = "";
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<OrderLineRow> Lines { get; set; } = [];
}

public sealed class OrderLineRow
{
    public int OrderId { get; set; }
    public int LineNumber { get; set; }
    public int ProductId { get; set; }
    public ProductRow Product { get; set; } = null!;
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal Net { get; set; }
    public decimal Tax { get; set; }
}

public sealed class OrderNumberRow
{
    public int Year { get; set; }
    public int LastNumber { get; set; }
}

public sealed class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
{
    public DbSet<CustomerRow> Customers => Set<CustomerRow>();
    public DbSet<ProductRow> Products => Set<ProductRow>();
    public DbSet<OrderRow> Orders => Set<OrderRow>();
    public DbSet<OrderNumberRow> OrderNumbers => Set<OrderNumberRow>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<CustomerRow>(e =>
        {
            e.ToTable("Customers");
            e.Property(c => c.Id).ValueGeneratedNever();
            e.Property(c => c.Country).HasColumnType("char(2)");
            e.Property(c => c.CreditLimit).HasPrecision(12, 2);
            e.Property(c => c.DiscountPercent).HasPrecision(5, 2);
        });
        model.Entity<ProductRow>(e =>
        {
            e.ToTable("Products");
            e.Property(p => p.Sku).HasColumnType("varchar(20)");
            e.Property(p => p.UnitPrice).HasPrecision(12, 2);
            e.Property(p => p.TaxPercent).HasPrecision(5, 2);
        });
        model.Entity<OrderRow>(e =>
        {
            e.ToTable("Orders");
            e.Property(o => o.Net).HasPrecision(12, 2);
            e.Property(o => o.Tax).HasPrecision(12, 2);
            e.Property(o => o.Total).HasPrecision(12, 2);
            e.Property(o => o.CreatedAt).HasColumnType("datetime");
            e.HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.OrderId);
        });
        model.Entity<OrderLineRow>(e =>
        {
            e.ToTable("OrderLines");
            e.HasKey(l => new { l.OrderId, l.LineNumber });
            e.HasOne(l => l.Product).WithMany().HasForeignKey(l => l.ProductId);
            e.Property(l => l.UnitPrice).HasPrecision(12, 2);
            e.Property(l => l.DiscountPercent).HasPrecision(5, 2);
            e.Property(l => l.Net).HasPrecision(12, 2);
            e.Property(l => l.Tax).HasPrecision(12, 2);
        });
        model.Entity<OrderNumberRow>(e =>
        {
            e.ToTable("OrderNumbers");
            e.HasKey(n => n.Year);
            e.Property(n => n.Year).ValueGeneratedNever();
        });
    }
}

/// <summary>Counts what goes over the wire: commands, and the start and end of transactions.</summary>
public sealed class RoundTripCounter : DbCommandInterceptor, IDbTransactionInterceptor
{
    private long _count;
    public long Count => Interlocked.Read(ref _count);
    private void Add() => Interlocked.Increment(ref _count);

    public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
    { Add(); return ValueTask.FromResult(result); }
    public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
    { Add(); return ValueTask.FromResult(result); }
    public override ValueTask<object?> ScalarExecutedAsync(DbCommand command, CommandExecutedEventData eventData, object? result, CancellationToken cancellationToken = default)
    { Add(); return ValueTask.FromResult(result); }

    public ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
    { Add(); return ValueTask.FromResult(result); }
    public Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    { Add(); return Task.CompletedTask; }
    public Task TransactionRolledBackAsync(DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    { Add(); return Task.CompletedTask; }
}
