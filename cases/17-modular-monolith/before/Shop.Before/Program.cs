using Shop.Before;

var connectionString = Environment.GetEnvironmentVariable("SHOP_DB")
    ?? "Host=localhost;Port=54320;Username=postgres;Password=local_dev_only;Database=shop_before";
ShopApp.Build(connectionString).Run();
