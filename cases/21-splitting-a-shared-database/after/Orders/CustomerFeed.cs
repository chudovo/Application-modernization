using System.Net.Http.Json;
using Npgsql;
using Shop.Common;

namespace Orders;

public record CustomerChanged(long Id, long CustomerId, string Name, string Status, decimal CreditLimit);

/// <summary>Reads the feed of the customer service and applies it to the copy in the database of the order service.</summary>
public sealed class CustomerFeed(NpgsqlDataSource db, HttpClient customers)
{
    private const int Batch = 500;

    /// <summary>Applies everything the customer service has published so far. Returns the number of changes applied.</summary>
    public async Task<int> CatchUpAsync(CancellationToken stop = default)
    {
        var applied = 0;
        while (true)
        {
            long position;
            await using (var connection = await db.OpenConnectionAsync(stop))
                position = (long)(await connection.ScalarAsync("SELECT last_id FROM feed_cursor WHERE feed = 'customers'"))!;

            var changes = await customers.GetFromJsonAsync<List<CustomerChanged>>($"/changes?after={position}&limit={Batch}", stop);
            if (changes!.Count == 0) return applied;
            applied += await ApplyAsync(changes, stop);
            if (changes.Count < Batch) return applied;
        }
    }

    private async Task<int> ApplyAsync(List<CustomerChanged> changes, CancellationToken stop)
    {
        await using var connection = await db.OpenConnectionAsync(stop);
        await using var transaction = await connection.BeginTransactionAsync(stop);

        // The position is locked: the background reader and a request that catches up by itself take turns.
        // Whoever comes second finds the position moved and skips what is already applied.
        var position = (long)(await connection.ScalarAsync("SELECT last_id FROM feed_cursor WHERE feed = 'customers' FOR UPDATE"))!;
        var applied = 0;
        foreach (var change in changes.Where(c => c.Id > position))
        {
            await connection.ExecuteAsync(
                """
                INSERT INTO order_customers (id, name, status, credit_limit) VALUES ($1, $2, $3, $4)
                ON CONFLICT (id) DO UPDATE SET name = EXCLUDED.name, status = EXCLUDED.status, credit_limit = EXCLUDED.credit_limit
                """, change.CustomerId, change.Name, change.Status, change.CreditLimit);

            // What a blocked customer means for orders is a rule of this service, applied where the orders are.
            if (change.Status == "blocked")
                await connection.ExecuteAsync("UPDATE orders SET status = 'on_hold' WHERE customer_id = $1 AND status = 'open'", change.CustomerId);
            else if (change.Status == "active")
                await connection.ExecuteAsync("UPDATE orders SET status = 'open' WHERE customer_id = $1 AND status = 'on_hold'", change.CustomerId);
            position = change.Id;
            applied++;
        }

        // The copy and the position are one transaction: a change is applied once, or not yet.
        await connection.ExecuteAsync("UPDATE feed_cursor SET last_id = $1 WHERE feed = 'customers'", position);
        await transaction.CommitAsync(stop);
        return applied;
    }
}

/// <summary>Reads the feed all the time. If the customer service is away, it tries again and nothing else stops.</summary>
public sealed class CustomerFeedReader(CustomerFeed feed, OrdersOptions options, ILogger<CustomerFeedReader> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        var failing = false;
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await feed.CatchUpAsync(stop);
                failing = false;
            }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                if (!failing) log.LogWarning("The customer feed cannot be read: {Message}. Trying again.", e.Message);
                failing = true;
            }
            try { await Task.Delay(options.PollMilliseconds, stop); } catch (OperationCanceledException) { }
        }
    }
}
