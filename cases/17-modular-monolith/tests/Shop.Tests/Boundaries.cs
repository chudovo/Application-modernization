using System.Reflection;
using Npgsql;
using Xunit;

namespace Shop.Tests;

/// <summary>
/// The contract cannot tell a modular monolith from a ball of mud: both answer the same. These tests look at
/// what the contract cannot see, in the assemblies and in the database.
/// </summary>
public sealed class Boundaries
{
    private static readonly Dictionary<string, Assembly> Modules = new()
    {
        ["Shop.Catalog"] = typeof(Catalog.CatalogModule).Assembly,
        ["Shop.Billing"] = typeof(Billing.BillingModule).Assembly,
        ["Shop.Orders"] = typeof(Orders.OrdersModule).Assembly,
    };

    [Theory]
    [InlineData("Shop.Catalog")]
    [InlineData("Shop.Billing")]
    [InlineData("Shop.Orders", "Shop.Billing", "Shop.Catalog")]
    public void A_module_references_only_the_modules_it_is_allowed_to(string module, params string[] allowed)
    {
        var referenced = Modules[module].GetReferencedAssemblies().Select(a => a.Name!)
            .Where(name => name.StartsWith("Shop.") && name != "Shop.Platform").Order();
        Assert.Equal(allowed, referenced);
    }

    [Fact]
    public void The_platform_knows_no_module()
    {
        var referenced = typeof(Platform.UnitOfWork).Assembly.GetReferencedAssemblies().Select(a => a.Name!);
        Assert.DoesNotContain(referenced, name => name.StartsWith("Shop."));
    }

    [Theory]
    [InlineData("Shop.Catalog")]
    [InlineData("Shop.Billing")]
    [InlineData("Shop.Orders")]
    public void Everything_public_in_a_module_is_a_contract_or_the_switch_that_turns_it_on(string module)
    {
        var leaked = Modules[module].GetExportedTypes()
            .Where(type => type.Namespace != module + ".Contracts" && type.FullName != $"{module}.{module.Split('.')[1]}Module")
            .Select(type => type.FullName);
        Assert.Empty(leaked);
    }

    [Fact]
    public async Task No_foreign_key_crosses_a_schema()
    {
        await using var shop = await ShopSystem.StartAsync(Version.ModularMonolith);
        var crossing = await shop.AdminQueryAsync(
            "SELECT c.conname FROM pg_constraint c JOIN pg_class own ON own.oid = c.conrelid JOIN pg_class target ON target.oid = c.confrelid " +
            "WHERE c.contype = 'f' AND own.relnamespace <> target.relnamespace", row => row.GetString(0));
        Assert.Empty(crossing);
    }

    [Fact]
    public async Task For_comparison_the_monolith_has_three_foreign_keys_between_the_future_modules()
    {
        await using var shop = await ShopSystem.StartAsync(Version.Monolith);
        var owner = new Dictionary<string, string>
        {
            ["products"] = "catalog", ["orders"] = "orders", ["order_lines"] = "orders", ["customers"] = "billing", ["invoices"] = "billing",
        };
        var keys = await shop.AdminQueryAsync(
            "SELECT own.relname, target.relname FROM pg_constraint c JOIN pg_class own ON own.oid = c.conrelid JOIN pg_class target ON target.oid = c.confrelid " +
            "WHERE c.contype = 'f'", row => (From: row.GetString(0), To: row.GetString(1)));
        var crossing = keys.Where(key => owner[key.From] != owner[key.To]).Select(key => $"{key.From} -> {key.To}").Order();
        Assert.Equal(["invoices -> orders", "order_lines -> products", "orders -> customers"], crossing);
    }

    [Fact]
    public async Task Each_module_role_has_rights_on_its_own_schema_and_on_nothing_else()
    {
        await using var shop = await ShopSystem.StartAsync(Version.ModularMonolith);
        var rights = await shop.AdminQueryAsync(
            "SELECT r.rolname, t.schemaname, t.tablename, p.privilege, has_table_privilege(r.rolname, format('%I.%I', t.schemaname, t.tablename), p.privilege) " +
            "FROM pg_roles r, pg_tables t, unnest(ARRAY['SELECT', 'INSERT', 'UPDATE', 'DELETE']) AS p(privilege) " +
            "WHERE r.rolname IN ('catalog_module', 'orders_module', 'billing_module', 'shop_app') AND t.schemaname IN ('catalog', 'orders', 'billing')",
            row => (Role: row.GetString(0), Schema: row.GetString(1), Table: row.GetString(2), Privilege: row.GetString(3), Granted: row.GetBoolean(4)));

        Assert.Equal(4 * 5 * 4, rights.Count);   // four roles, five tables, four privileges
        Assert.All(rights, right => Assert.Equal(right.Role == right.Schema + "_module", right.Granted));
    }

    [Fact]
    public async Task A_statement_that_reaches_into_another_module_is_refused_by_the_database()
    {
        await using var shop = await ShopSystem.StartAsync(Version.ModularMonolith);
        await using var pool = NpgsqlDataSource.Create(shop.ConnectionString("shop_app"));
        await using var connection = await pool.OpenConnectionAsync();

        // The login of the application has no rights of its own.
        var alone = await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand("SELECT count(*) FROM orders.orders", connection).ExecuteScalarAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, alone.SqlState);

        // As the orders module it reads the orders, and is stopped at the join the monolith used to make.
        await using var transaction = await connection.BeginTransactionAsync();
        await new NpgsqlCommand("SET LOCAL ROLE orders_module", connection, transaction).ExecuteNonQueryAsync();
        Assert.Equal(0L, await new NpgsqlCommand("SELECT count(*) FROM orders.orders", connection, transaction).ExecuteScalarAsync());
        var join = await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(
            "SELECT l.sku, p.name FROM orders.order_lines l JOIN catalog.products p ON p.sku = l.sku", connection, transaction).ExecuteScalarAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, join.SqlState);
    }
}
