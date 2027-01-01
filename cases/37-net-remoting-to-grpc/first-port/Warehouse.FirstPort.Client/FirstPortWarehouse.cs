using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Net.Client;
using Warehouse.Contracts;

namespace Warehouse.FirstPort
{
    /// <summary>The first port of the client side: every method of IWarehouse calls the rpc of the same name.</summary>
    public sealed class FirstPortWarehouse : IWarehouse
    {
        private readonly Wire.WarehouseService.WarehouseServiceClient client;
        private readonly Dictionary<IStockListener, IDisposable> subscriptions = new Dictionary<IStockListener, IDisposable>();

        private FirstPortWarehouse(GrpcChannel channel)
        {
            client = new Wire.WarehouseService.WarehouseServiceClient(channel);
        }

        public static FirstPortWarehouse Connect(string address, string certificateFile = null)
        {
            byte[] pinned = certificateFile == null ? null : File.ReadAllBytes(certificateFile);
#if NET48
            var handler = new WinHttpHandler();
            if (pinned != null) handler.ServerCertificateValidationCallback = (request, certificate, chain, errors) => certificate.RawData.SequenceEqual(pinned);
#else
            var handler = new SocketsHttpHandler { EnableMultipleHttp2Connections = true };
            if (pinned != null) handler.SslOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, errors) => certificate != null && certificate.GetRawCertData().SequenceEqual(pinned);
#endif
            return new FirstPortWarehouse(GrpcChannel.ForAddress(address, new GrpcChannelOptions { HttpHandler = handler, DisposeHttpClient = true }));
        }

        internal static Article FromWire(Wire.Article wire)
        {
            return new Article
            {
                Number = wire.Number,
                Name = wire.Name,
                Price = (decimal)wire.Price,
                Available = wire.Available,
                AvailableFrom = wire.AvailableFrom.ToDateTime(),
                Remark = wire.Remark,
            };
        }

        internal static Reservation FromWire(Wire.Reservation wire)
        {
            return new Reservation { Number = wire.Number, Article = wire.Article, Quantity = wire.Quantity, ReservedBy = wire.ReservedBy, At = wire.At.ToDateTime() };
        }

        public Article Find(string number)
        {
            return FromWire(client.Find(new Wire.ArticleRequest { Number = number }));
        }

        public Article[] Search(string text, int max, out int total)
        {
            Wire.SearchReply reply = client.Search(new Wire.SearchRequest { Text = text, Max = max });
            total = reply.Total;
            return reply.Articles.Select(FromWire).ToArray();
        }

        public decimal Quote(string number, int quantity)
        {
            return (decimal)client.Quote(new Wire.QuoteRequest { Number = number, Quantity = quantity }).Amount;
        }

        public Reservation Reserve(string number, int quantity)
        {
            return FromWire(client.Reserve(new Wire.ReserveRequest { Number = number, Quantity = quantity }));
        }

        public Reservation[] Reservations()
        {
            return client.Reservations(new Empty()).Reservations.Select(FromWire).ToArray();
        }

        public IPickList OpenPickList(string customer)
        {
            return new FirstPortPickList(client, client.OpenPickList(new Wire.OpenRequest { Customer = customer }).Id, customer);
        }

        public void Subscribe(IStockListener listener)
        {
            var call = client.Subscribe(new Empty());
            lock (subscriptions) subscriptions[listener] = call;
            Task.Run(async () =>
            {
                try
                {
                    while (await call.ResponseStream.MoveNext(CancellationToken.None))
                        listener.Changed(call.ResponseStream.Current.Number, call.ResponseStream.Current.Available);
                }
                catch (Exception) { }
            });
        }

        public void Unsubscribe(IStockListener listener)
        {
            IDisposable call;
            lock (subscriptions)
            {
                if (!subscriptions.TryGetValue(listener, out call)) return;
                subscriptions.Remove(listener);
            }
            call.Dispose();
        }

        public void Audit(string text)
        {
            client.Audit(new Wire.AuditRequest { Text = text });
        }

        public string[] AuditTrail()
        {
            return client.AuditTrail(new Empty()).Entries.ToArray();
        }

        public byte[] DataSheet(string number)
        {
            return client.DataSheet(new Wire.ArticleRequest { Number = number }).Data.ToByteArray();
        }
    }

    internal sealed class FirstPortPickList : IPickList
    {
        private readonly Wire.WarehouseService.WarehouseServiceClient client;
        private readonly Wire.PickListId id;

        public FirstPortPickList(Wire.WarehouseService.WarehouseServiceClient client, string id, string customer)
        {
            this.client = client;
            this.id = new Wire.PickListId { Id = id };
            Customer = customer;
        }

        public string Customer { get; }

        public void Add(string number, int quantity)
        {
            client.AddLine(new Wire.AddRequest { Id = id.Id, Number = number, Quantity = quantity });
        }

        public PickSummary Summary()
        {
            Wire.PickSummary wire = client.Summary(id);
            return new PickSummary
            {
                Customer = wire.Customer,
                Total = (decimal)wire.Total,
                Lines = wire.Lines.Select(line => new PickLine { Article = FirstPortWarehouse.FromWire(line.Article), Quantity = line.Quantity }).ToArray(),
            };
        }

        public decimal Total => Summary().Total;

        public Reservation[] Commit()
        {
            return client.Commit(id).Reservations.Select(FirstPortWarehouse.FromWire).ToArray();
        }

        public void Discard()
        {
            client.Discard(id);
        }
    }
}
