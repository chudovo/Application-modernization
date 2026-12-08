using System.Runtime.InteropServices;
using Billing;

// A scheduler knows three things about a run: that it started, that it ended, and the exit code.
//   0    every day up to yesterday is billed, or another run is doing it right now
//   1    the run failed; the scheduler should try again and somebody should hear about it
//   143  the platform asked the run to stop (SIGTERM); the next run carries on
using var stop = new CancellationTokenSource();
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, signal => { signal.Cancel = true; stop.Cancel(); });
using var sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, signal => { signal.Cancel = true; stop.Cancel(); });

try
{
    var options = Options.FromEnvironment();
    return await new NightlyRun(options).RunAsync(stop.Token);
}
catch (OperationCanceledException) when (stop.IsCancellationRequested)
{
    Log.Write("warning", "Stopped on request. Nothing is left half-done; the next run carries on.");
    return 143;
}
catch (Exception error)
{
    Log.Write("error", error.Message, ("exception", error.ToString()));
    return 1;
}
