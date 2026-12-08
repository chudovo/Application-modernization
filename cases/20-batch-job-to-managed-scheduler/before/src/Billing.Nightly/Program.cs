using System;
using System.Configuration;
using System.Globalization;
using System.IO;

namespace Billing
{
    // Started by Windows Task Scheduler every night at 00:30, task "Billing Nightly".
    internal static class Program
    {
        private static void Main()
        {
            try
            {
                var today = Clock.Now.Date;

                // The last day that was billed. If the server was off for a night, the next run makes up for it.
                var lastRun = State.ReadLastRun();
                var day = lastRun.HasValue ? lastRun.Value.AddDays(1) : today.AddDays(-1);

                for (; day < today; day = day.AddDays(1))
                {
                    Log.Write("Billing " + day.ToString("yyyy-MM-dd"));
                    var invoices = Invoicing.InvoiceDay(day);
                    Export.Write(day, invoices);
                    State.WriteLastRun(day);
                    Log.Write(invoices.Count + " invoices");
                }
            }
            catch (Exception ex)
            {
                Log.Write("ERROR " + ex);
            }
        }
    }

    internal static class Settings
    {
        // Everything came from App.config. The environment variable is there for the tests.
        public static string Get(string key, string variable)
        {
            return Environment.GetEnvironmentVariable(variable) ?? ConfigurationManager.AppSettings[key];
        }

        public static string Database { get { return Get("Database", "BILLING_DB"); } }
        public static string StateFolder { get { return Get("StateFolder", "BILLING_STATE_DIR"); } }
        public static string ExportFolder { get { return Get("ExportFolder", "BILLING_EXPORT_DIR"); } }
        public static string LogFolder { get { return Get("LogFolder", "BILLING_LOG_DIR"); } }

        // Stands for the work a real job does per order: rendering a PDF, calling a tax service.
        public static int OrderDelayMs { get { return int.Parse(Environment.GetEnvironmentVariable("BILLING_ORDER_DELAY_MS") ?? "0"); } }
    }

    internal static class Clock
    {
        // The clock of the server, in the time zone of the server. BILLING_NOW is the one seam added for the tests:
        // a moment in UTC that the job takes for "now".
        public static DateTime Now
        {
            get
            {
                var fixedNow = Environment.GetEnvironmentVariable("BILLING_NOW");
                if (fixedNow == null) return DateTime.Now;
                return DateTime.Parse(fixedNow, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal).ToLocalTime();
            }
        }
    }

    internal static class State
    {
        private static string LastRunFile { get { return Path.Combine(Settings.StateFolder, "last-run.txt"); } }

        public static DateTime? ReadLastRun()
        {
            if (!File.Exists(LastRunFile)) return null;
            return DateTime.ParseExact(File.ReadAllText(LastRunFile).Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static void WriteLastRun(DateTime day)
        {
            Directory.CreateDirectory(Settings.StateFolder);
            File.WriteAllText(LastRunFile, day.ToString("yyyy-MM-dd"));
        }
    }

    internal static class Log
    {
        public static void Write(string message)
        {
            Directory.CreateDirectory(Settings.LogFolder);
            File.AppendAllText(Path.Combine(Settings.LogFolder, "nightly.log"),
                DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message + Environment.NewLine);
        }
    }
}
