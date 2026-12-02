using System.Text;
using Dispatch;
using Microsoft.Extensions.Options;

// Windows-1252 is not built into .NET on any platform; the files from the ERP are written in it.
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.Configure<DispatchOptions>(builder.Configuration.GetSection("Dispatch"));
builder.Services.AddSingleton<Processor>();
builder.Services.AddHostedService<Worker>();
var host = builder.Build();

// A Windows service that cannot reach its folders sits in the list as "Running". A container must not:
// it says why and exits, and the platform shows it as failed.
var problem = Processor.CheckFolders(host.Services.GetRequiredService<IOptions<DispatchOptions>>().Value);
if (problem is not null)
{
    host.Services.GetRequiredService<ILogger<Program>>().LogCritical("Cannot start: {Problem}", problem);
    host.Dispose(); // flushes the log
    return 1;
}

host.Run();
return Environment.ExitCode;
