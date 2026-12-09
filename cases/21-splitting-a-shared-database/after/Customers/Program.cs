using Customers;

CustomersApp.Build(new CustomersOptions(
    Environment.GetEnvironmentVariable("CUSTOMERS_DB") ?? "Host=localhost;Port=54321;Username=customers_svc;Password=local_dev_only;Database=customers",
    Environment.GetEnvironmentVariable("ORDERS_URL") ?? "http://localhost:5002",
    Transitional: Environment.GetEnvironmentVariable("CUSTOMERS_TRANSITIONAL") == "true")).Run();
