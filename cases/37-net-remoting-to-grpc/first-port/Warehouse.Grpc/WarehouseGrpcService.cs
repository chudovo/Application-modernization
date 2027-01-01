using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Warehouse.Contracts;

namespace Warehouse.FirstPort.Server;

/// <summary>
/// The first port: the methods of the remoted WarehouseService and PickList, moved into a gRPC service one by one.
/// It compiles, and a demonstration with one client works.
/// </summary>
public class WarehouseGrpcService(Store store) : Wire.WarehouseService.WarehouseServiceBase
{
    private int nextReservation = 1; // was a field of the singleton; a gRPC service object lives for one call
    private readonly int slowSeconds = Settings.Int("SLOW_SECONDS", 8);
    private readonly int auditDelay = Settings.Int("AUDIT_DELAY_MS", 1000);

    private static Wire.Article ToWire(Store.Item item) => new()
    {
        Number = item.Number,
        Name = item.Name,
        Price = (double)item.Price,
        Available = item.Available,
        AvailableFrom = Timestamp.FromDateTime(item.AvailableFrom.ToUniversalTime()), // FromDateTime refuses a DateTime that is not UTC
        Remark = item.Remark ?? "", // a string field refuses null
    };

    private static Wire.Reservation ToWire(Reservation r) => new()
    {
        Number = r.Number, Article = r.Article, Quantity = r.Quantity, ReservedBy = r.ReservedBy, At = Timestamp.FromDateTime(r.At),
    };

    public override Task<Wire.Article> Find(Wire.ArticleRequest request, ServerCallContext context)
    {
        lock (store.Sync)
            return Task.FromResult(store.Items.TryGetValue(request.Number, out Store.Item item) ? ToWire(item) : new Wire.Article()); // a handler must not return null
    }

    public override Task<Wire.SearchReply> Search(Wire.SearchRequest request, ServerCallContext context)
    {
        lock (store.Sync)
        {
            var found = store.Order.Select(number => store.Items[number])
                .Where(item => item.Name.Contains(request.Text, StringComparison.OrdinalIgnoreCase) || item.Number.Contains(request.Text, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var reply = new Wire.SearchReply { Total = found.Count };
            reply.Articles.AddRange(found.Take(request.Max).Select(ToWire));
            return Task.FromResult(reply);
        }
    }

    public override async Task<Wire.QuoteReply> Quote(Wire.QuoteRequest request, ServerCallContext context)
    {
        decimal price;
        lock (store.Sync)
        {
            Store.Item item = store.Known(request.Number);
            if (request.Quantity <= 0) throw new ArgumentException("The quantity must be positive.", "quantity");
            if (request.Quantity % item.PackSize != 0) throw new ArgumentException(request.Number + " is sold in packs of " + item.PackSize + ".", "quantity");
            price = item.Price;
        }
        if (request.Number == "A-700") await Task.Delay(slowSeconds * 1000);
        decimal discount = request.Quantity >= 1000 ? 0.90m : request.Quantity >= 100 ? 0.95m : 1m;
        return new Wire.QuoteReply { Amount = (double)Math.Round(price * request.Quantity * discount, 2, MidpointRounding.AwayFromZero) };
    }

    public override Task<Wire.Reservation> Reserve(Wire.ReserveRequest request, ServerCallContext context)
    {
        Reservation reservation;
        int available;
        lock (store.Sync)
        {
            Store.Item item = store.Known(request.Number);
            if (request.Quantity <= 0) throw new ArgumentException("The quantity must be positive.", "quantity");
            if (item.Available < request.Quantity) throw new InsufficientStockException(request.Number, request.Quantity, item.Available);
            item.Reserved += request.Quantity;
            available = item.Available;
            reservation = Book(request.Number, request.Quantity);
        }
        store.Notify(request.Number, available);
        return Task.FromResult(ToWire(reservation));
    }

    private Reservation Book(string number, int quantity)
    {
        var reservation = new Reservation { Number = nextReservation++, Article = number, Quantity = quantity, ReservedBy = CurrentUser.Name ?? "", At = DateTime.UtcNow };
        store.Reservations.Add(reservation);
        return reservation;
    }

    public override Task<Wire.ReservationList> Reservations(Empty request, ServerCallContext context)
    {
        var reply = new Wire.ReservationList();
        lock (store.Sync) reply.Reservations.AddRange(store.Reservations.Select(ToWire));
        return Task.FromResult(reply);
    }

    public override async Task Subscribe(Empty request, IServerStreamWriter<Wire.StockChange> responseStream, ServerCallContext context)
    {
        // Was: listeners.Add(listener), and Notify called listener.Changed for each of them.
        Action<string, int> listener = (number, available) => responseStream.WriteAsync(new Wire.StockChange { Number = number, Available = available });
        store.Changed += listener;
        try { await Task.Delay(Timeout.Infinite, context.CancellationToken); }
        catch (OperationCanceledException) { }
        finally { store.Changed -= listener; }
    }

    public override async Task<Empty> Audit(Wire.AuditRequest request, ServerCallContext context)
    {
        if (request.Text == null) throw new ArgumentNullException("text");
        string user = CurrentUser.Name ?? "";
        await Task.Delay(auditDelay);
        lock (store.Sync) store.Trail.Add(user + ": " + request.Text);
        return new Empty();
    }

    public override Task<Wire.AuditTrailReply> AuditTrail(Empty request, ServerCallContext context)
    {
        var reply = new Wire.AuditTrailReply();
        lock (store.Sync) reply.Entries.AddRange(store.Trail);
        return Task.FromResult(reply);
    }

    public override Task<Wire.DataSheetReply> DataSheet(Wire.ArticleRequest request, ServerCallContext context)
    {
        lock (store.Sync) store.Known(request.Number);
        if (request.Number != "A-900") return Task.FromResult(new Wire.DataSheetReply());
        byte[] sheet = new byte[6_000_000];
        for (int i = 0; i < sheet.Length; i++) sheet[i] = (byte)((i * 31 + i / 7) % 251);
        return Task.FromResult(new Wire.DataSheetReply { Data = ByteString.CopyFrom(sheet) });
    }

    // The pick list was an object on the server. gRPC has no such thing, so the lists are kept in a dictionary by id.

    public override Task<Wire.PickListId> OpenPickList(Wire.OpenRequest request, ServerCallContext context)
    {
        string id = Guid.NewGuid().ToString("N");
        lock (store.Sync) store.PickLists[id] = new Store.PickListState { Customer = request.Customer };
        return Task.FromResult(new Wire.PickListId { Id = id });
    }

    public override Task<Empty> AddLine(Wire.AddRequest request, ServerCallContext context)
    {
        int available;
        lock (store.Sync)
        {
            Store.PickListState list = store.PickLists[request.Id];
            Store.Item item = store.Known(request.Number);
            if (request.Quantity <= 0) throw new ArgumentException("The quantity must be positive.", "quantity");
            if (item.Available < request.Quantity) throw new InsufficientStockException(request.Number, request.Quantity, item.Available);
            item.Held += request.Quantity;
            available = item.Available;
            list.Lines.Add((request.Number, request.Quantity));
        }
        store.Notify(request.Number, available);
        return Task.FromResult(new Empty());
    }

    public override Task<Wire.PickSummary> Summary(Wire.PickListId request, ServerCallContext context)
    {
        lock (store.Sync)
        {
            Store.PickListState list = store.PickLists[request.Id];
            var summary = new Wire.PickSummary { Customer = list.Customer };
            decimal total = 0;
            foreach (var (number, quantity) in list.Lines)
            {
                Store.Item item = store.Items[number];
                summary.Lines.Add(new Wire.PickLine { Article = ToWire(item), Quantity = quantity });
                total += Math.Round(item.Price * quantity, 2, MidpointRounding.AwayFromZero);
            }
            summary.Total = (double)total;
            return Task.FromResult(summary);
        }
    }

    public override Task<Wire.ReservationList> Commit(Wire.PickListId request, ServerCallContext context)
    {
        var reply = new Wire.ReservationList();
        lock (store.Sync)
        {
            Store.PickListState list = store.PickLists[request.Id];
            foreach (var (number, quantity) in list.Lines)
            {
                store.Items[number].Held -= quantity;
                store.Items[number].Reserved += quantity;
                reply.Reservations.Add(ToWire(Book(number, quantity)));
            }
            store.PickLists.Remove(request.Id);
        }
        return Task.FromResult(reply);
    }

    public override Task<Empty> Discard(Wire.PickListId request, ServerCallContext context)
    {
        var changes = new List<(string, int)>();
        lock (store.Sync)
        {
            Store.PickListState list = store.PickLists[request.Id];
            foreach (var (number, quantity) in list.Lines)
            {
                store.Items[number].Held -= quantity;
                changes.Add((number, store.Items[number].Available));
            }
            store.PickLists.Remove(request.Id);
        }
        foreach (var (number, available) in changes) store.Notify(number, available);
        return Task.FromResult(new Empty());
    }
}
