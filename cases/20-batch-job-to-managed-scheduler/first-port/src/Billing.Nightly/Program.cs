using System;
using System.Globalization;
using System.IO;

namespace Billing
{
    // Started by the scheduler every night at 00:30.
    internal static class Program
    {
        private static void Main()
        {
            try
            {
                var today = Clock.Now.Date;

                // The last day that was billed. If a night was missed, the next run makes up for it.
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
        // App.config became environment variables with the old values as defaults, folders next to the application.
        private static string Get(string variable, string otherwise)
        {
            return Environment.GetEnvironmentVariable(variable) ?? otherwise;
        }

        public static string Database { get { return Get("BILLING_DB", "Host=localhost;Database=billing;Username=billing;Password=billing"); } }
        public static string StateFolder { get { return Get("BILLING_STATE_DIR", Path.Combine(AppContext.BaseDirectory, "state")); } }
        public static string ExportFolder { get { return Get("BILLING_EXPORT_DIR", Path.Combine(AppContext.BaseDirectory, "export")); } }

        public static int OrderDelayMs { get { return int.Parse(Get("BILLING_ORDER_DELAY_MS", "0")); } }
    }

    internal static class Clock
    {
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
        // The log file became standard output, where a container platform collects it.
        public static void Write(string message)
        {
            Console.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " " + message);
        }
    }
}
