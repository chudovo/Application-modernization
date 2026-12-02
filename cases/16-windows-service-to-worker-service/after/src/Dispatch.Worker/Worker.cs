using Microsoft.Extensions.Options;

namespace Dispatch;

public sealed class Worker(Processor processor, IOptions<DispatchOptions> options, IHostApplicationLifetime lifetime, ILogger<Worker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            // Whatever the previous container left behind when it was killed.
            processor.Recover();
            logger.LogInformation("Watching {DataRoot}", options.Value.DataRoot);

            // One pass at a time: the next tick is awaited only after the pass has returned.
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(options.Value.PollMilliseconds));
            do
            {
                await processor.ProcessInboxAsync(stoppingToken);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // SIGTERM: nothing is in progress any more.
        }
        catch (Exception ex)
        {
            // The old service wrote the error to the event log and stayed "Running". Here the process ends with an
            // error code, the platform restarts it, and Recover() picks the file up again.
            logger.LogCritical(ex, "The worker cannot continue");
            Environment.ExitCode = 1;
            lifetime.StopApplication();
        }
    }
}
