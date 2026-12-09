using System.Net.Http.Json;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Split.Tests;

/// <summary>The feed of customer changes: the one way to lose a change, and what prevents it.</summary>
public sealed class FeedTraps(ITestOutputHelper output)
{
    private const string TriggerWithoutLock =
        """
        CREATE OR REPLACE FUNCTION customer_changed() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            INSERT INTO customer_changes (customer_id, name, status, credit_limit) VALUES (NEW.id, NEW.name, NEW.status, NEW.credit_limit);
            RETURN NULL;
        END $$;
        """;

    [Fact(DisplayName = "F1 Without the lock in the trigger, a change that commits late is never delivered")]
    public async Task Late_commit_is_lost_without_the_lock()
    {
        await using var shop = await Deployment.StartAsync(Version.TwoDatabases);
        var slow = await shop.NewCustomerAsync("Slow GmbH");
        var fast = await shop.NewCustomerAsync("Fast GmbH");
        var slowOrder = await shop.OrderAsync(slow.Id, 10m);
        var fastOrder = await shop.OrderAsync(fast.Id, 10m);
        await Deployment.ExecuteAsync(shop.CustomersDb, TriggerWithoutLock);

        // A transaction changes one customer and takes its time: an import, a slow request, a session left open.
        await using var connection = new NpgsqlConnection(shop.CustomersDb);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await new NpgsqlCommand($"UPDATE customers SET name = 'Slow AG' WHERE id = {slow.Id}", connection, transaction).ExecuteNonQueryAsync();

        // Meanwhile another customer is renamed. Its change has the higher id and is committed first.
        await shop.Customers.PutAsJsonAsync($"/customers/{fast.Id}", new { name = "Fast AG", creditLimit = 1000m });
        await Client.EventuallyAsync(async () => (await shop.GetOrderAsync(fastOrder.Id)).Customer == "Fast AG", "the later change arrives");

        await transaction.CommitAsync();
        await Task.Delay(1500);   // fifteen more looks at the feed

        Assert.Equal("Slow AG", (await shop.Customers.GetFromJsonAsync<Customer>($"/customers/{slow.Id}"))!.Name);
        Assert.Equal("Slow GmbH", (await shop.GetOrderAsync(slowOrder.Id)).Customer);
        output.WriteLine("RESULT feed without the lock: the customer service says 'Slow AG', the order service still says 'Slow GmbH' 1.5 s after the commit, and no error anywhere");
    }

    [Fact(DisplayName = "F2 With the lock, the second change waits for the first, and both are delivered")]
    public async Task Late_commit_is_delivered_with_the_lock()
    {
        await using var shop = await Deployment.StartAsync(Version.TwoDatabases);
        var slow = await shop.NewCustomerAsync("Slow GmbH");
        var fast = await shop.NewCustomerAsync("Fast GmbH");
        var slowOrder = await shop.OrderAsync(slow.Id, 10m);
        var fastOrder = await shop.OrderAsync(fast.Id, 10m);

        await using var connection = new NpgsqlConnection(shop.CustomersDb);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await new NpgsqlCommand($"UPDATE customers SET name = 'Slow AG' WHERE id = {slow.Id}", connection, transaction).ExecuteNonQueryAsync();

        var rename = shop.Customers.PutAsJsonAsync($"/customers/{fast.Id}", new { name = "Fast AG", creditLimit = 1000m });
        await Task.Delay(500);
        Assert.False(rename.IsCompleted);   // the price: one writer of customers at a time

        await transaction.CommitAsync();
        await rename;
        await Client.EventuallyAsync(async () => (await shop.GetOrderAsync(slowOrder.Id)).Customer == "Slow AG" && (await shop.GetOrderAsync(fastOrder.Id)).Customer == "Fast AG", "both changes arrive");
    }

    [Fact(DisplayName = "F3 An order service with an empty copy rebuilds it from the start of the feed")]
    public async Task Copy_is_rebuilt_from_zero()
    {
        await using var shop = await Deployment.StartAsync(Version.TwoDatabases);
        var customers = new List<Customer>();
        for (var i = 0; i < 30; i++) customers.Add(await shop.NewCustomerAsync($"Customer {i}"));
        await shop.Customers.PutAsJsonAsync($"/customers/{customers[3].Id}", new { name = "Renamed", creditLimit = 50m });
        await shop.Customers.PostAsync($"/customers/{customers[4].Id}/block", null);
        await shop.Customers.DeleteAsync($"/customers/{customers[5].Id}");
        await Client.EventuallyAsync(async () => await CopyAsync() == await SourceAsync(), "the copy is complete");

        await shop.OrdersService.StopAsync();
        await Deployment.ExecuteAsync(shop.OrdersDb, "DELETE FROM order_customers; UPDATE feed_cursor SET last_id = 0");
        await shop.OrdersService.StartAsync();

        await Client.EventuallyAsync(async () => await CopyAsync() == await SourceAsync(), "the copy is rebuilt");

        async Task<string> SourceAsync() => await Deployment.ScalarAsync<string>(shop.CustomersDb,
            "SELECT coalesce(string_agg(id || '|' || name || '|' || status || '|' || credit_limit, ';' ORDER BY id), '') FROM customers");
        async Task<string> CopyAsync() => await Deployment.ScalarAsync<string>(shop.OrdersDb,
            "SELECT coalesce(string_agg(id || '|' || name || '|' || status || '|' || credit_limit, ';' ORDER BY id), '') FROM order_customers WHERE status <> 'deleted'");
    }
}
