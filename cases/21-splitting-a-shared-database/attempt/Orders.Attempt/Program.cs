using Orders.Attempt;

OrdersApp.Build(
    Environment.GetEnvironmentVariable("ORDERS_DB") ?? "Host=localhost;Port=54322;Username=postgres;Password=local_dev_only;Database=orders",
    Environment.GetEnvironmentVariable("CUSTOMERS_URL") ?? "http://localhost:5001").Run();
