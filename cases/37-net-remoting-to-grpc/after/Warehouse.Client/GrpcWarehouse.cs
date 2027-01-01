using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Warehouse.Contracts;

namespace Warehouse.Client
{
    /// <summary>
    /// The object the client code receives where it used to call Activator.GetObject. The interface is the old one,
    /// and so is what a caller can observe: null, the exception types, the user that travels with a call, Audit that returns at once.
    /// </summary>
    public sealed class GrpcWarehouse : IWarehouse, IDisposable
    {
        private readonly GrpcChannel channel;
        private readonly Wire.WarehouseApi.WarehouseApiClient api;
        private readonly Wire.PickListApi.PickListApiClient lists;
        private readonly Dictionary<IStockListener, CancellationTokenSource> subscriptions = new Dictionary<IStockListener, CancellationTokenSource>();
        private int auditFailures;

        /// <summary>.NET Remoting waited for an answer as long as it took. Every call here gives up after this time.</summary>
        public TimeSpan Deadline = TimeSpan.FromSeconds(5);

        /// <summary>Audit calls the server did not accept. Nobody could count them before.</summary>
        public int AuditFailures => auditFailures;

        private GrpcWarehouse(GrpcChannel channel)
        {
            this.channel = channel;
            api = new Wire.WarehouseApi.WarehouseApiClient(channel);
            lists = new Wire.PickListApi.PickListApiClient(channel);
        }

        /// <param name="address">https://host:port</param>
        /// <param name="certificateFile">a .cer file with the certificate the server must present, or null to trust the machine's certificate store</param>
        public static GrpcWarehouse Connect(string address, string certificateFile = null)
        {
            byte[] pinned = certificateFile == null ? null : File.ReadAllBytes(certificateFile); // DER, as a .cer file holds it
#if NET48
            var handler = new WinHttpHandler();
            if (pinned != null) handler.ServerCertificateValidationCallback = (request, certificate, chain, errors) => certificate.RawData.SequenceEqual(pinned);
#else
            var handler = new SocketsHttpHandler { EnableMultipleHttp2Connections = true };
            if (pinned != null) handler.SslOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, errors) => certificate != null && certificate.GetRawCertData().SequenceEqual(pinned);
#endif
            return new GrpcWarehouse(GrpcChannel.ForAddress(address, new GrpcChannelOptions { HttpHandler = handler, DisposeHttpClient = true }));
        }

        internal CallOptions Options(TimeSpan? deadline = null)
        {
            // What the logical call context did without a line of code: the user travels with every call.
            // A "-bin" header carries bytes, so a name may contain any character.
            var headers = new Metadata { { "x-user-bin", Encoding.UTF8.GetBytes(CurrentUser.Name ?? "") } };
            return new CallOptions(headers, DateTime.UtcNow.Add(deadline ?? Deadline));
        }

        /// <summary>The status codes and trailers of the server, turned back into the exceptions the client code catches.</summary>
        internal static Exception Translate(RpcException e)
        {
            string kind = e.Trailers.GetValue("x-error");
            switch (e.StatusCode)
            {
                case StatusCode.FailedPrecondition when kind == "insufficient-stock":
                    return new InsufficientStockException(e.Trailers.GetValue("x-number"), int.Parse(e.Trailers.GetValue("x-requested")), int.Parse(e.Trailers.GetValue("x-available")));
                case StatusCode.InvalidArgument:
                    return new ArgumentException(e.Status.Detail, e.Trailers.GetValue("x-param"));
                case StatusCode.NotFound when kind == "pick-list-gone":
                    return new PickListGoneException(e.Status.Detail);
                case StatusCode.DeadlineExceeded:
                    return new TimeoutException("The warehouse did not answer in time.", e);
                default:
                    return e; // a fault of the server: the client learns that it happened, not what it was
            }
        }

        internal static T Call<T>(Func<T> call)
        {
            try { return call(); }
            catch (RpcException e)
            {
                Exception translated = Translate(e);
                if (translated == e) throw;
                throw translated;
            }
        }

        public Article Find(string number)
        {
            return Convert.FromWire(Call(() => api.Find(new Wire.ArticleRequest { Number = number ?? "" }, Options())).Article);
        }

        public Article[] Search(string text, int max, out int total)
        {
            Wire.SearchReply reply = Call(() => api.Search(new Wire.SearchRequest { Text = text ?? "", Max = max }, Options()));
            total = reply.Total;
            return reply.Articles.Select(Convert.FromWire).ToArray();
        }

        public decimal Quote(string number, int quantity)
        {
            return Convert.FromWire(Call(() => api.Quote(new Wire.QuoteRequest { Number = number ?? "", Quantity = quantity }, Options())).Amount);
        }

        public Reservation Reserve(string number, int quantity)
        {
            return Convert.FromWire(Call(() => api.Reserve(new Wire.ReserveRequest { Number = number ?? "", Quantity = quantity }, Options())));
        }

        public Reservation[] Reservations()
        {
            return Call(() => api.Reservations(new Empty(), Options())).Reservations.Select(Convert.FromWire).ToArray();
        }

        public IPickList OpenPickList(string customer)
        {
            string id = Call(() => lists.Open(new Wire.OpenRequest { Customer = customer ?? "" }, Options())).Id;
            return new GrpcPickList(this, lists, id, customer);
        }

        public void Subscribe(IStockListener listener)
        {
            var stop = new CancellationTokenSource();
            var call = api.Watch(new Empty(), new CallOptions(Options().Headers, cancellationToken: stop.Token));
            IAsyncStreamReader<Wire.StockEvent> events = call.ResponseStream;

            // Subscribe used to be a call that returned when the listener was registered. The stream is open when the
            // server has sent its first message, so that is what this method waits for.
            Task<bool> first = Task.Run(() => events.MoveNext(CancellationToken.None));
            bool confirmed;
            try { confirmed = first.Wait(Deadline) && first.Result && events.Current.KindCase == Wire.StockEvent.KindOneofCase.Subscribed; }
            catch (AggregateException e) when (e.InnerException is RpcException rpc) { stop.Cancel(); call.Dispose(); throw Translate(rpc); }
            if (!confirmed) { stop.Cancel(); call.Dispose(); throw new TimeoutException("The warehouse did not confirm the subscription."); }

            lock (subscriptions) subscriptions[listener] = stop;
            Task.Run(async () =>
            {
                try
                {
                    while (await events.MoveNext(CancellationToken.None).ConfigureAwait(false))
                        if (events.Current.KindCase == Wire.StockEvent.KindOneofCase.Changed)
                            listener.Changed(events.Current.Changed.Number, events.Current.Changed.Available);
                }
                catch (Exception) { } // unsubscribed, the server has gone, or the listener has thrown
                finally { call.Dispose(); }
            });
        }

        public void Unsubscribe(IStockListener listener)
        {
            CancellationTokenSource stop;
            lock (subscriptions)
            {
                if (!subscriptions.TryGetValue(listener, out stop)) return;
                subscriptions.Remove(listener);
            }
            stop.Cancel();
        }

        public void Audit(string text)
        {
            // [OneWay] promised two things: the caller does not wait, and the caller never sees a failure.
            try
            {
                var call = api.AuditAsync(new Wire.AuditRequest { Text = text }, Options());
                call.ResponseAsync.ContinueWith(answer =>
                {
                    if (answer.Exception != null) Interlocked.Increment(ref auditFailures);
                    call.Dispose();
                });
            }
            catch (Exception)
            {
                Interlocked.Increment(ref auditFailures);
            }
        }

        public string[] AuditTrail()
        {
            return Call(() => api.AuditTrail(new Empty(), Options())).Entries.ToArray();
        }

        public byte[] DataSheet(string number)
        {
            return Call(() =>
            {
                using (var call = api.DataSheet(new Wire.ArticleRequest { Number = number ?? "" }, Options(TimeSpan.FromSeconds(60))))
                using (var sheet = new MemoryStream())
                {
                    bool any = false;
                    while (Task.Run(() => call.ResponseStream.MoveNext(CancellationToken.None)).GetAwaiter().GetResult())
                    {
                        call.ResponseStream.Current.Data.WriteTo(sheet);
                        any = true;
                    }
                    return any ? sheet.ToArray() : null;
                }
            });
        }

        public void Dispose()
        {
            lock (subscriptions)
            {
                foreach (CancellationTokenSource stop in subscriptions.Values) stop.Cancel();
                subscriptions.Clear();
            }
            channel.Dispose();
        }
    }

    /// <summary>What the client holds instead of a proxy to an object on the server: the id of a pick list.</summary>
    internal sealed class GrpcPickList : IPickList
    {
        private readonly GrpcWarehouse warehouse;
        private readonly Wire.PickListApi.PickListApiClient lists;
        private readonly Wire.PickListRef id;

        public GrpcPickList(GrpcWarehouse warehouse, Wire.PickListApi.PickListApiClient lists, string id, string customer)
        {
            this.warehouse = warehouse;
            this.lists = lists;
            this.id = new Wire.PickListRef { Id = id };
            Customer = customer;
        }

        public string Customer { get; }

        public void Add(string number, int quantity)
        {
            GrpcWarehouse.Call(() => lists.Add(new Wire.AddRequest { Id = id.Id, Number = number ?? "", Quantity = quantity }, warehouse.Options()));
        }

        public PickSummary Summary()
        {
            return Convert.FromWire(GrpcWarehouse.Call(() => lists.Summary(id, warehouse.Options())));
        }

        public decimal Total => Summary().Total;

        public Reservation[] Commit()
        {
            return GrpcWarehouse.Call(() => lists.Commit(id, warehouse.Options())).Reservations.Select(Convert.FromWire).ToArray();
        }

        public void Discard()
        {
            GrpcWarehouse.Call(() => lists.Discard(id, warehouse.Options()));
        }
    }
}
