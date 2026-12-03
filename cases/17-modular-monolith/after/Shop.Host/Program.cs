using Shop.Host;

var connectionString = Environment.GetEnvironmentVariable("SHOP_DB")
    ?? "Host=localhost;Port=54320;Username=shop_app;Password=local_dev_only;Database=shop_modules";
ShopApp.Build(connectionString).Run();
