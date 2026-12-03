using Shop.Attempt.Host;

var connectionString = Environment.GetEnvironmentVariable("SHOP_DB")
    ?? "Host=localhost;Port=54320;Password=local_dev_only;Database=shop_modules";
ShopApp.Build(connectionString).Run();
