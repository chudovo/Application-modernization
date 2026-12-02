using System.Globalization;

namespace Dispatch;

public sealed class Worker(IConfiguration configuration, ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var settings = configuration.GetSection("Dispatch");
        CultureInfo.DefaultThreadCurrentCulture = new CultureInfo(settings["Culture"]!);
        var processor = new Processor(settings["DataRoot"]!, int.Parse(settings["SimulatedWorkPerLineMilliseconds"]!));
        logger.LogInformation("Watching {DataRoot}", settings["DataRoot"]);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // As in OnStop of the old service: a file in progress is finished first.
                processor.ProcessInbox(() => stoppingToken.IsCancellationRequested);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Pass failed");
            }
            await Task.Delay(int.Parse(settings["PollMilliseconds"]!), stoppingToken);
        }
    }
}
