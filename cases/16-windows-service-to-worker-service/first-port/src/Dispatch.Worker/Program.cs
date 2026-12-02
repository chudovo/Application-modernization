using Dispatch;

// The first port: the Windows service moved into a Worker Service with as few changes as it takes to compile and start.
// ServiceBase became BackgroundService, the timer became a loop, the event log became ILogger, App.config became
// appsettings.json. Processor.cs is the old file with its "using" lines tidied. Kept because the tests run against it too.
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddHostedService<Worker>();
builder.Build().Run();
