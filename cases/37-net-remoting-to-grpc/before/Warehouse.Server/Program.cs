using System;
using System.Collections;
using System.Runtime.Remoting;
using System.Runtime.Remoting.Channels;
using System.Runtime.Remoting.Channels.Tcp;
using System.Runtime.Remoting.Lifetime;
using System.Runtime.Serialization.Formatters;
using System.Threading;

namespace Warehouse.Server
{
    internal static class Program
    {
        private static void Main()
        {
            int port = Setting("PORT", 8085);
            int lease = Setting("LEASE_SECONDS", 300);

            // Full: without it the server refuses the listener object a client passes to Subscribe.
            // It also lets a caller send any serializable type to the server, which is why this channel must never face a network.
            BinaryServerFormatterSinkProvider serverSink = new BinaryServerFormatterSinkProvider();
            serverSink.TypeFilterLevel = TypeFilterLevel.Full;
            Hashtable properties = new Hashtable();
            properties["port"] = port;
            properties["bindTo"] = "127.0.0.1";
            properties["machineName"] = "localhost";
            ChannelServices.RegisterChannel(new TcpChannel(properties, new BinaryClientFormatterSinkProvider(), serverSink), false);

            // Off: the client receives the exception the server threw. The default hides it from every caller on another machine.
            RemotingConfiguration.CustomErrorsMode = CustomErrorsModes.Off;

            // The defaults are 5 minutes, 2 minutes on every call and a check every 10 seconds.
            LifetimeServices.LeaseTime = TimeSpan.FromSeconds(lease);
            LifetimeServices.RenewOnCallTime = TimeSpan.FromSeconds(Math.Min(lease, 120));
            if (lease < 60) LifetimeServices.LeaseManagerPollTime = TimeSpan.FromSeconds(1);

            RemotingConfiguration.RegisterWellKnownServiceType(typeof(WarehouseService), "Warehouse.rem", WellKnownObjectMode.Singleton);

            Console.WriteLine("Warehouse on tcp://localhost:" + port + "/Warehouse.rem, lease " + lease + " s, " + Environment.Version);
            Thread.Sleep(Timeout.Infinite);
        }

        internal static int Setting(string name, int fallback)
        {
            string value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(value) ? fallback : int.Parse(value);
        }
    }
}
