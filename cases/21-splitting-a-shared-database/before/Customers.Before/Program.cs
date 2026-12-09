using Customers.Before;

var connectionString = Environment.GetEnvironmentVariable("SHOP_DB")
    ?? "Host=localhost;Port=54321;Username=postgres;Password=local_dev_only;Database=shop";
CustomersApp.Build(connectionString).Run();
