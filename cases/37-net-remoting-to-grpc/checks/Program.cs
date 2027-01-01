using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Warehouse.Contracts;

namespace Warehouse.Checks
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            if (args.Length < 2)
            {
                Console.WriteLine("usage: Checks remoting|first-port|after <address> [bench] [--expect-failures A,B] [--may-fail C,D]");
                return 2;
            }
            string target = args[0], address = args[1];
            string[] expected = Option(args, "--expect-failures"), mayFail = Option(args, "--may-fail");
            Console.WriteLine("Client: " + RuntimeInformation.FrameworkDescription + " on " + RuntimeInformation.OSDescription.Trim() + ", time zone " + TimeZoneInfo.Local.Id
                + " (UTC offset on 1 March 2027: " + TimeZoneInfo.Local.GetUtcOffset(new DateTime(2027, 3, 1)) + ")");
            Console.WriteLine("Target: " + target + " at " + address);

            IWarehouse warehouse = Connect(target, address);
            CurrentUser.Name = "checks";

            if (args.Contains("bench")) { Bench.Run(warehouse); return 0; }

            var failed = new List<string>();
            var all = Checks.All();
            var total = Stopwatch.StartNew();
            foreach (Check check in all)
            {
                var time = Stopwatch.StartNew();
                try
                {
                    string note = check.Run(warehouse);
                    Console.WriteLine("PASS " + check.Id + "  " + check.Title + (note == null ? "" : "  [" + note + "]") + "  (" + time.ElapsedMilliseconds + " ms)");
                }
                catch (Exception e)
                {
                    failed.Add(check.Id);
                    string reason = e is CheckFailed ? e.Message : e.GetType().Name + ": " + e.Message.Replace("\r", "").Replace("\n", " ");
                    if (reason.Length > 300) reason = reason.Substring(0, 300) + "...";
                    Console.WriteLine("FAIL " + check.Id + "  " + check.Title + "  -- " + reason + "  (" + time.ElapsedMilliseconds + " ms)");
                }
                finally { CurrentUser.Name = "checks"; }
            }

            string[] contract = all.Where(c => !c.Id.StartsWith("D")).Select(c => c.Id).ToArray();
            string[] differences = all.Where(c => c.Id.StartsWith("D")).Select(c => c.Id).ToArray();
            Console.WriteLine();
            Console.WriteLine("Contract: " + contract.Count(id => !failed.Contains(id)) + " of " + contract.Length + " passed. Differences: "
                + differences.Count(id => !failed.Contains(id)) + " of " + differences.Length + " passed. " + total.Elapsed.TotalSeconds.ToString("0") + " s.");
            Console.WriteLine("Failed: " + (failed.Count == 0 ? "none" : string.Join(" ", failed)));

            string[] unexpected = failed.Except(expected).Except(mayFail).ToArray();
            string[] missing = expected.Except(failed).ToArray();
            if (unexpected.Length == 0 && missing.Length == 0)
            {
                if (expected.Length > 0 || mayFail.Length > 0) Console.WriteLine("This is the list the README gives for " + target + ".");
                return 0;
            }
            if (unexpected.Length > 0) Console.WriteLine("Not expected to fail: " + string.Join(" ", unexpected));
            if (missing.Length > 0) Console.WriteLine("Expected to fail, but passed: " + string.Join(" ", missing));
            return 1;
        }

        private static string[] Option(string[] args, string name)
        {
            int at = Array.IndexOf(args, name);
            return at < 0 || at + 1 >= args.Length ? new string[0] : args[at + 1].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static IWarehouse Connect(string target, string address)
        {
            string certificate = Environment.GetEnvironmentVariable("CERT_FILE");
            switch (target)
            {
                case "after": return Client.GrpcWarehouse.Connect(address, certificate);
                case "first-port": return FirstPort.FirstPortWarehouse.Connect(address, certificate);
                case "remoting":
#if NET48
                    return RemotingClient.Connect(address);
#else
                    throw new PlatformNotSupportedException(".NET Remoting exists on .NET Framework only. Run bin/Release/net48/Checks.exe.");
#endif
                default: throw new ArgumentException("Unknown target " + target);
            }
        }
    }

#if NET48
    internal static class RemotingClient
    {
        /// <summary>What the desktop client does at start: a channel that can also receive calls, and a proxy for the server object.</summary>
        public static IWarehouse Connect(string address)
        {
            var serverSink = new System.Runtime.Remoting.Channels.BinaryServerFormatterSinkProvider();
            serverSink.TypeFilterLevel = System.Runtime.Serialization.Formatters.TypeFilterLevel.Full;
            var properties = new System.Collections.Hashtable();
            properties["port"] = 0; // any free port: the server calls the listener back on it
            properties["bindTo"] = "127.0.0.1";
            properties["machineName"] = "localhost";
            var channel = new System.Runtime.Remoting.Channels.Tcp.TcpChannel(properties, new System.Runtime.Remoting.Channels.BinaryClientFormatterSinkProvider(), serverSink);
            System.Runtime.Remoting.Channels.ChannelServices.RegisterChannel(channel, false);
            return (IWarehouse)Activator.GetObject(typeof(IWarehouse), address);
        }
    }
#endif
}
