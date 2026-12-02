using System;
using System.Configuration;
using System.Diagnostics;
using System.Globalization;
using System.ServiceProcess;
using System.Threading;
using Timer = System.Timers.Timer;

namespace Dispatch
{
    /// <summary>
    /// The service as it has run for years: a timer, a folder, the Windows event log.
    /// The Service Control Manager starts it, stops it and waits for it.
    /// </summary>
    public sealed class DispatchService : ServiceBase
    {
        private readonly object _pass = new object();
        private Timer _timer;
        private Processor _processor;
        private volatile bool _stopping;

        public DispatchService()
        {
            ServiceName = "Dispatch";
            CanStop = true;
            AutoLog = true;
        }

        protected override void OnStart(string[] args)
        {
            var settings = ConfigurationManager.AppSettings;
            // Numbers in the files are German. The server's regional settings happen to match; this makes it explicit.
            CultureInfo.DefaultThreadCurrentCulture = new CultureInfo(settings["Culture"]);

            _processor = new Processor(settings["DataRoot"], int.Parse(settings["SimulatedWorkPerLineMilliseconds"]));
            _timer = new Timer(double.Parse(settings["PollMilliseconds"], CultureInfo.InvariantCulture));
            _timer.Elapsed += (sender, e) => Pass();
            _timer.Start();
            EventLog.WriteEntry("Watching " + settings["DataRoot"]);
        }

        private void Pass()
        {
            // The timer fires again while a long file is still being processed.
            if (!Monitor.TryEnter(_pass)) return;
            try
            {
                _processor.ProcessInbox(() => _stopping);
            }
            catch (Exception ex)
            {
                EventLog.WriteEntry(ex.ToString(), EventLogEntryType.Error);
            }
            finally
            {
                Monitor.Exit(_pass);
            }
        }

        protected override void OnStop()
        {
            _stopping = true;
            _timer.Stop();
            // A file in progress is finished first. The Service Control Manager is asked to wait.
            RequestAdditionalTime(120000);
            lock (_pass) { }
        }
    }
}
