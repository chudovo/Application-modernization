namespace Dispatch;

/// <summary>Read from the environment: Dispatch__DataRoot, Dispatch__PollMilliseconds and so on.</summary>
public sealed class DispatchOptions
{
    /// <summary>No default. A worker that guesses where its data is processes nothing and reports nothing.</summary>
    public string DataRoot { get; set; } = "";
    public int PollMilliseconds { get; set; } = 2000;
    /// <summary>A file is taken only when it has not been written to for this long. See README: this replaces the Windows file lock.</summary>
    public int QuietPeriodMilliseconds { get; set; } = 3000;
    public string Culture { get; set; } = "de-DE";
    /// <summary>Stands in for the work each order line causes downstream.</summary>
    public int SimulatedWorkPerLineMilliseconds { get; set; }
}
