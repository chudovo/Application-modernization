using Customers.Attempt;

CustomersApp.Build(
    Environment.GetEnvironmentVariable("CUSTOMERS_DB") ?? "Host=localhost;Port=54321;Username=postgres;Password=local_dev_only;Database=customers",
    Environment.GetEnvironmentVariable("ORDERS_URL") ?? "http://localhost:5002").Run();
