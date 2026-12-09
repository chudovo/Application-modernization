using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Npgsql;
using Xunit;
using Xunit.Abstractions;

namespace Split.Tests;

/// <summary>
/// The move itself: from two old applications on one database to two services on two servers, with the
/// scripts in database/migration, while requests keep coming.
/// </summary>
public sealed class Move(ITestOutputHelper output)
{
    private const string Fingerprint =
        """
        SELECT coalesce(string_agg(line, E'\n' ORDER BY line), '') FROM (
            SELECT 'column ' || table_name || '.' || column_name || ' ' || data_type || ' null=' || is_nullable || ' default=' || coalesce(column_default, '-') || ' identity=' || coalesce(identity_generation, '-') AS line
              FROM information_schema.columns WHERE table_schema = 'public'
            UNION ALL SELECT 'constraint ' || conrelid::regclass || ' ' || conname || ' ' || pg_get_constraintdef(oid) FROM pg_constraint WHERE connamespace = 'public'::regnamespace
            UNION ALL SELECT 'index ' || indexdef FROM pg_indexes WHERE schemaname = 'public'
            UNION ALL SELECT 'trigger ' || pg_get_triggerdef(oid) FROM pg_trigger WHERE NOT tgisinternal
            UNION ALL SELECT 'function ' || proname || ' ' || md5(prosrc) FROM pg_proc WHERE pronamespace = 'public'::regnamespace
            UNION ALL SELECT 'grant ' || table_name || ' ' || grantee || ' ' || privilege_type FROM information_schema.role_table_grants WHERE table_schema = 'public' AND grantee <> 'postgres'
        ) lines
        """;

    private static Func<string, Microsoft.AspNetCore.Builder.WebApplication> NewCustomers(Deployment shop, string db, bool transitional) =>
        url => global::Customers.CustomersApp.Build(new(Deployment.As(db, "customers_svc"), shop.OrdersService.Url, transitional), Deployment.At(url));

    private static Func<string, Microsoft.AspNetCore.Builder.WebApplication> NewOrders(Deployment shop, string db) =>
        url => global::Orders.OrdersApp.Build(new(Deployment.As(db, "orders_svc"), shop.CustomersService.Url), Deployment.At(url));

    private static string Publisher(string sharedDb) =>
        $"{Deployment.SharedServerFromOrdersServer} dbname={new NpgsqlConnectionStringBuilder(sharedDb).Database}";

    private static async Task<string> SubscribeAsync(Deployment shop, string shared)
    {
        await Deployment.RunScriptAsync(shared, "03-publish.sql");
        var target = await shop.CreateDatabaseAsync(Deployment.OrdersServer, "orders", "orders.sql");
        await Deployment.RunScriptAsync(target, "04-subscribe.sql", ("publisher", Publisher(shared)));
        await Client.EventuallyAsync(async () => await Deployment.ScalarAsync<bool>(target,
            "SELECT count(*) = 4 AND bool_and(srsubstate = 'r') FROM pg_subscription_rel"), "the first copy of the four tables is complete", seconds: 60);
        return target;
    }

    private static Task SealedOnTargetAsync(string target) => Client.EventuallyAsync(
        async () => await Deployment.ScalarAsync<bool>(target, "SELECT sealed FROM move_marker"), "the seal arrives on the new database", seconds: 60);

    [Fact(DisplayName = "V1 The whole move under load: no accepted order is lost, the copy matches, the limits hold")]
    public async Task The_whole_move_under_load()
    {
        await using var shop = await Deployment.StartSharedForMoveAsync();
        var shared = shop.CustomersDb;
        var load = new Load(shop);
        await load.SeedAsync(customers: 24);
        load.Start(workers: 6);

        await load.PhaseAsync("old applications, shared database");

        await Deployment.RunScriptAsync(shared, "01-expand.sql");
        await load.PhaseAsync("after 01-expand, old applications");

        await shop.CustomersService.ReplaceAsync(NewCustomers(shop, shared, transitional: true));
        await load.PhaseAsync("customer service (transitional release), old order application");

        await shop.OrdersService.ReplaceAsync(NewOrders(shop, shared));
        await load.PhaseAsync("customer service (transitional release), order service");

        await shop.CustomersService.ReplaceAsync(NewCustomers(shop, shared, transitional: false));
        await load.PhaseAsync("both services, shared database");

        // Before step 2: every order must find its customer in the copy, or the new foreign key cannot be validated.
        await Client.EventuallyAsync(async () => await Deployment.ScalarAsync<long>(shared,
            "SELECT count(*) FROM orders o WHERE NOT EXISTS (SELECT FROM order_customers c WHERE c.id = o.customer_id)") == 0, "the copy has caught up");
        await Deployment.RunScriptAsync(shared, "02-contract.sql");
        await load.PhaseAsync("after 02-contract");

        // One server, and already nothing in common: neither login can read the tables of the other service.
        foreach (var (user, table) in new[] { ("orders_svc", "customers"), ("orders_svc", "customer_changes"), ("customers_svc", "orders"), ("customers_svc", "order_customers") })
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => Deployment.ExecuteAsync(Deployment.As(shared, user), $"SELECT 1 FROM {table} LIMIT 1"));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }

        var target = await SubscribeAsync(shop, shared);
        await load.PhaseAsync("replicating to the new server");

        var seal = load.Elapsed;
        await Deployment.RunScriptAsync(shared, "05-seal.sql");
        await SealedOnTargetAsync(target);
        await Deployment.RunScriptAsync(target, "06-switch.sql");
        await shop.OrdersService.ReplaceAsync(NewOrders(shop, target));
        shop.OrdersDb = target;
        var back = load.Elapsed;
        await load.PhaseAsync("order service on its own server");

        await Deployment.RunScriptAsync(shared, "07-drop.sql");
        await load.PhaseAsync("after 07-drop");
        await load.StopAsync();

        // ---- what is left ----
        await Client.EventuallyAsync(async () =>
            await Deployment.ScalarAsync<long>(target, "SELECT last_id FROM feed_cursor") == await Deployment.ScalarAsync<long>(shared, "SELECT max(id) FROM customer_changes"),
            "the order service has read the whole feed");

        var stored = (await Deployment.QueryAsync(target, "SELECT id, customer_id, total FROM orders", row => (Id: row.GetInt64(0), CustomerId: row.GetInt64(1), Total: row.GetDecimal(2))))
            .ToDictionary(o => o.Id);
        var lost = load.Accepted.Where(o => !stored.TryGetValue(o.Id, out var row) || row.CustomerId != o.CustomerId || row.Total != o.Total).ToList();
        Assert.Empty(lost);
        Assert.InRange(stored.Count, load.Accepted.Count, load.Accepted.Count + load.OrdersWithoutAnswer);

        const string customerList = "SELECT coalesce(string_agg(id || '|' || name || '|' || status || '|' || credit_limit, ';' ORDER BY id), '') FROM ";
        Assert.Equal(await Deployment.ScalarAsync<string>(shared, customerList + "customers"), await Deployment.ScalarAsync<string>(target, customerList + "order_customers"));

        Assert.Equal(0, await Deployment.ScalarAsync<long>(target,
            "SELECT count(*) FROM orders o JOIN order_customers c ON c.id = o.customer_id WHERE (c.status = 'blocked' AND o.status = 'open') OR (c.status = 'active' AND o.status = 'on_hold')"));
        Assert.Equal(0, await Deployment.ScalarAsync<long>(target,
            """
            SELECT count(*) FROM order_customers c
            WHERE credit_limit < (SELECT coalesce(sum(total), 0) FROM orders o WHERE o.customer_id = c.id AND o.status IN ('open', 'on_hold'))
            """));

        // The old database has the tables of the customer service and nothing else, exactly as a fresh one would.
        var freshCustomers = await shop.CreateDatabaseAsync(Deployment.SharedServer, "fresh_customers", "customers.sql");
        var freshOrders = await shop.CreateDatabaseAsync(Deployment.OrdersServer, "fresh_orders", "orders.sql");
        Assert.Equal(await Deployment.ScalarAsync<string>(freshCustomers, Fingerprint), await Deployment.ScalarAsync<string>(shared, Fingerprint));
        Assert.Equal(await Deployment.ScalarAsync<string>(freshOrders, Fingerprint), await Deployment.ScalarAsync<string>(target, Fingerprint));
        Assert.Equal(0, await Deployment.ScalarAsync<long>(shared, "SELECT count(*) FROM pg_replication_slots WHERE database = current_database()"));

        var customers = await Deployment.ScalarAsync<long>(shared, "SELECT count(*) FROM customers");
        var changes = await Deployment.ScalarAsync<long>(shared, "SELECT max(id) FROM customer_changes");
        output.WriteLine($"RESULT move under load: {load.Requests} requests in {load.Elapsed.TotalSeconds:F0} s; {load.Accepted.Count} orders accepted, {stored.Count} in the new database, 0 lost; " +
                         $"{customers} customers and {changes} changes in the feed, copy identical; {load.Refused} requests refused by a rule; " +
                         $"{load.Failed} requests failed while a service was being replaced ({load.OrdersWithoutAnswer} of them orders)");
        output.WriteLine($"RESULT move under load: from the seal to the order service answering on the new server {(back - seal).TotalMilliseconds:F0} ms; " +
                         $"longest time without an accepted order around the switch {load.LongestGapAround(seal, back).TotalMilliseconds:F0} ms");
        foreach (var line in load.PhaseLines) output.WriteLine("RESULT   " + line);
    }

    /// <summary>Both services on the shared database after step 2, with a little data, replicating to the new server.</summary>
    private static async Task<(Deployment Shop, string Shared, string Target, Customer Customer)> ReplicatingAsync()
    {
        var shop = await Deployment.StartSharedForMoveAsync();
        var shared = shop.CustomersDb;
        var customer = await shop.NewCustomerAsync("Meyer GmbH", 100_000m);
        for (var i = 0; i < 5; i++) await shop.OrderAsync(customer.Id, 10m);

        await Deployment.RunScriptAsync(shared, "01-expand.sql");
        await shop.CustomersService.ReplaceAsync(NewCustomers(shop, shared, transitional: false));
        await shop.OrdersService.ReplaceAsync(NewOrders(shop, shared));
        await Deployment.RunScriptAsync(shared, "02-contract.sql");
        var target = await SubscribeAsync(shop, shared);
        return (shop, shared, target, customer);
    }

    [Fact(DisplayName = "V2 Sequences are not replicated: without setval the first order on the new server is a duplicate key")]
    public async Task Sequences_are_not_replicated()
    {
        var (shop, shared, target, customer) = await ReplicatingAsync();
        await using var _ = shop;
        await Deployment.RunScriptAsync(shared, "05-seal.sql");
        await SealedOnTargetAsync(target);

        Assert.Equal(5, await Deployment.ScalarAsync<long>(target, "SELECT count(*) FROM orders"));
        var insert = $"INSERT INTO orders (customer_id, reference, total) VALUES ({customer.Id}, 'PO-6', 10)";
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => Deployment.ExecuteAsync(target, insert));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        output.WriteLine($"RESULT new server before step 6, first INSERT: {duplicate.MessageText}");

        await Deployment.RunScriptAsync(target, "06-switch.sql");
        await shop.OrdersService.ReplaceAsync(NewOrders(shop, target));
        Assert.Equal(6, (await shop.OrderAsync(customer.Id, 10m)).Id);
    }

    [Fact(DisplayName = "V3 After the seal, an instance that still points at the old database cannot write")]
    public async Task A_forgotten_instance_is_refused()
    {
        var (shop, shared, target, customer) = await ReplicatingAsync();
        await using var _ = shop;
        await Deployment.RunScriptAsync(shared, "05-seal.sql");
        await SealedOnTargetAsync(target);
        await Deployment.RunScriptAsync(target, "06-switch.sql");

        // The order service was not restarted: it is the forgotten instance.
        var late = await shop.PlaceAsync(customer.Id, 10m);
        Assert.Equal(HttpStatusCode.InternalServerError, late.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await shop.Orders.GetAsync("/orders")).StatusCode);   // reading the old tables still works
        var denied = await Assert.ThrowsAsync<PostgresException>(() => Deployment.ExecuteAsync(Deployment.As(shared, "orders_svc"),
            $"INSERT INTO orders (customer_id, reference, total) VALUES ({customer.Id}, 'late', 10)"));
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        Assert.Equal(5, await Deployment.ScalarAsync<long>(shared, "SELECT count(*) FROM orders"));
        output.WriteLine($"RESULT forgotten instance after the seal: place an order {(int)late.StatusCode}; SQL: {denied.MessageText}");
    }

    [Fact(DisplayName = "V4 Without the REVOKE in the seal, the forgotten instance answers 201 and the order is in the wrong database")]
    public async Task A_forgotten_instance_without_the_revoke()
    {
        var (shop, shared, target, customer) = await ReplicatingAsync();
        await using var _ = shop;
        await Deployment.ExecuteAsync(shared, "UPDATE move_marker SET sealed = true");   // the seal without its second line
        await SealedOnTargetAsync(target);
        await Deployment.RunScriptAsync(target, "06-switch.sql");

        var late = await shop.PlaceAsync(customer.Id, 10m);
        Assert.Equal(HttpStatusCode.Created, late.StatusCode);
        var (old, moved) = (await Deployment.ScalarAsync<long>(shared, "SELECT count(*) FROM orders"), await Deployment.ScalarAsync<long>(target, "SELECT count(*) FROM orders"));
        Assert.Equal((6, 5), (old, moved));
        output.WriteLine($"RESULT forgotten instance without the REVOKE: place an order {(int)late.StatusCode}; old database {old} orders, new database {moved}");
    }
}

/// <summary>Users of both applications, for as long as the move takes.</summary>
public sealed class Load(Deployment shop)
{
    public record AcceptedOrder(long Id, long CustomerId, decimal Total, TimeSpan At);

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _workers = [];
    private readonly ConcurrentDictionary<long, string> _customers = new();
    private readonly ConcurrentBag<AcceptedOrder> _accepted = [];
    private int _requests, _refused, _failed, _ordersWithoutAnswer, _names;
    private (int Requests, int Accepted, int Failed) _phaseStart;

    public TimeSpan Elapsed => _clock.Elapsed;
    public int Requests => _requests;
    public int Refused => _refused;
    public int Failed => _failed;
    public int OrdersWithoutAnswer => _ordersWithoutAnswer;
    public List<AcceptedOrder> Accepted => _accepted.ToList();
    public List<string> PhaseLines { get; } = [];

    public async Task SeedAsync(int customers)
    {
        for (var i = 0; i < customers; i++)
        {
            var customer = await shop.NewCustomerAsync($"Customer {Interlocked.Increment(ref _names)}", 3000m);
            _customers[customer.Id] = customer.Name;
        }
    }

    public void Start(int workers)
    {
        for (var worker = 0; worker < workers; worker++)
        {
            var number = worker;
            _workers.Add(Task.Run(() => WorkAsync(number, workers)));
        }
    }

    /// <summary>Lets the load run in the current state for a while and notes what happened in it.</summary>
    public async Task PhaseAsync(string name, int milliseconds = 1500)
    {
        await Task.Delay(milliseconds);
        var now = (_requests, _accepted.Count, _failed);
        PhaseLines.Add($"{name}: {now.Item1 - _phaseStart.Requests} requests, {now.Item2 - _phaseStart.Accepted} orders accepted, {now.Item3 - _phaseStart.Failed} failed");
        _phaseStart = now;
    }

    public async Task StopAsync()
    {
        _stop.Cancel();
        await Task.WhenAll(_workers);
    }

    public TimeSpan LongestGapAround(TimeSpan from, TimeSpan to)
    {
        var times = _accepted.Select(o => o.At).OrderBy(t => t).ToList();
        var before = times.LastOrDefault(t => t <= from);
        var after = times.FirstOrDefault(t => t >= to);
        return after == default ? TimeSpan.MaxValue : after - before;
    }

    private async Task WorkAsync(int worker, int workers)
    {
        var random = new Random(worker + 1);
        var myOrders = new List<long>();
        while (!_stop.IsCancellationRequested)
        {
            var ids = _customers.Keys.ToArray();
            var any = ids[random.Next(ids.Length)];
            // A customer is renamed and blocked by one worker only, so that the last answer it got is the truth.
            var mine = ids.Where(id => id % workers == worker).ToArray();
            var own = mine.Length > 0 ? mine[random.Next(mine.Length)] : any;
            var dice = random.Next(100);
            try
            {
                if (dice < 55)
                {
                    var total = random.Next(1, 40) * 10m;
                    var order = await SendAsync(() => shop.PlaceAsync(any, total, $"W{worker}"), isOrder: true);
                    if (order?.StatusCode == HttpStatusCode.Created)
                    {
                        var placed = await order.ReadAsync<Order>();
                        _accepted.Add(new AcceptedOrder(placed.Id, placed.CustomerId, placed.Total, _clock.Elapsed));
                        myOrders.Add(placed.Id);
                    }
                }
                else if (dice < 63)
                {
                    var name = $"Customer {Interlocked.Increment(ref _names)}";
                    var created = await SendAsync(() => shop.Customers.PostAsJsonAsync("/customers", new { name, email = $"{Guid.NewGuid():N}@example.com", creditLimit = 3000m }));
                    if (created?.StatusCode == HttpStatusCode.Created) _customers[(await created.ReadAsync<Customer>()).Id] = name;
                }
                else if (dice < 72)
                    await SendAsync(() => shop.Customers.PutAsJsonAsync($"/customers/{own}", new { name = $"Renamed {Interlocked.Increment(ref _names)}", creditLimit = 3000m }));
                else if (dice < 78)
                    await SendAsync(() => shop.Customers.PostAsync($"/customers/{own}/{(random.Next(2) == 0 ? "block" : "unblock")}", null));
                else if (dice < 90 && myOrders.Count > 0)
                    await SendAsync(() => shop.Orders.PostAsync($"/orders/{myOrders[random.Next(myOrders.Count)]}/{(random.Next(3) == 0 ? "cancel" : "deliver")}", null));
                else
                    await SendAsync(() => shop.Orders.GetAsync($"/orders?customer=customer&pageSize=10&page={random.Next(1, 4)}"));
            }
            catch (Exception) when (_stop.IsCancellationRequested) { }
            await Task.Delay(2);
        }
    }

    /// <summary>An answer, or null if the request failed: connection refused, cut off, or a 5xx.</summary>
    private async Task<HttpResponseMessage?> SendAsync(Func<Task<HttpResponseMessage>> request, bool isOrder = false)
    {
        Interlocked.Increment(ref _requests);
        try
        {
            var response = await request();
            if ((int)response.StatusCode < 400) return response;
            if ((int)response.StatusCode < 500) { Interlocked.Increment(ref _refused); return response; }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { }
        Interlocked.Increment(ref _failed);
        if (isOrder) Interlocked.Increment(ref _ordersWithoutAnswer);
        return null;
    }
}
