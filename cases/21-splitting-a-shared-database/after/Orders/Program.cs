using Orders;

OrdersApp.Build(new OrdersOptions(
    Environment.GetEnvironmentVariable("ORDERS_DB") ?? "Host=localhost;Port=54322;Username=orders_svc;Password=local_dev_only;Database=orders",
    Environment.GetEnvironmentVariable("CUSTOMERS_URL") ?? "http://localhost:5001")).Run();
