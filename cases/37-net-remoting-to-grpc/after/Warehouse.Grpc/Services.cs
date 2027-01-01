using System.Text;
using System.Threading.Channels;
using Google.Protobuf;
using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using Grpc.Core.Interceptors;
using Warehouse.Contracts;
using Convert = Warehouse.Client.Convert;

namespace Warehouse.Grpc;

public static class Caller
{
    /// <summary>The user the client sent with the call. As before it is a name the client states, not a proof of identity.</summary>
    public static string User(this ServerCallContext context)
    {
        byte[] user = context.RequestHeaders.GetValueBytes("x-user-bin");
        return user == null ? "" : Encoding.UTF8.GetString(user);
    }
}

public class WarehouseService(Stock stock, AuditLog audit) : Wire.WarehouseApi.WarehouseApiBase
{
    public override Task<Wire.FindReply> Find(Wire.ArticleRequest request, ServerCallContext context)
    {
        Article article = stock.Find(request.Number);
        return Task.FromResult(new Wire.FindReply { Article = article == null ? null : Convert.ToWire(article) });
    }

    public override Task<Wire.SearchReply> Search(Wire.SearchRequest request, ServerCallContext context)
    {
        var reply = new Wire.SearchReply();
        reply.Articles.AddRange(stock.Search(request.Text, request.Max, out int total).Select(Convert.ToWire));
        reply.Total = total;
        return Task.FromResult(reply);
    }

    public override async Task<Wire.QuoteReply> Quote(Wire.QuoteRequest request, ServerCallContext context) =>
        new Wire.QuoteReply { Amount = Convert.ToWire(await stock.Quote(request.Number, request.Quantity, context.CancellationToken)) };

    public override Task<Wire.Reservation> Reserve(Wire.ReserveRequest request, ServerCallContext context) =>
        Task.FromResult(Convert.ToWire(stock.Reserve(request.Number, request.Quantity, context.User())));

    public override Task<Wire.ReservationList> Reservations(Empty request, ServerCallContext context)
    {
        var reply = new Wire.ReservationList();
        reply.Reservations.AddRange(stock.Reservations().Select(Convert.ToWire));
        return Task.FromResult(reply);
    }

    public override async Task Watch(Empty request, IServerStreamWriter<Wire.StockEvent> responseStream, ServerCallContext context)
    {
        using Stock.Subscription subscription = stock.Subscribe();
        await responseStream.WriteAsync(new Wire.StockEvent { Subscribed = new Wire.Subscribed() });
        try
        {
            // One loop writes to the stream. A response stream does not accept two writes at a time.
            await foreach (var (number, available) in subscription.Changes.ReadAllAsync(context.CancellationToken))
                await responseStream.WriteAsync(new Wire.StockEvent { Changed = new Wire.StockChanged { Number = number, Available = available } });
        }
        catch (OperationCanceledException) { } // the client has unsubscribed or gone
    }

    public override Task<Empty> Audit(Wire.AuditRequest request, ServerCallContext context)
    {
        audit.Queue(context.User(), request.Text);
        return Task.FromResult(new Empty());
    }

    public override Task<Wire.AuditTrailReply> AuditTrail(Empty request, ServerCallContext context)
    {
        var reply = new Wire.AuditTrailReply();
        reply.Entries.AddRange(audit.Trail());
        return Task.FromResult(reply);
    }

    public override async Task DataSheet(Wire.ArticleRequest request, IServerStreamWriter<Wire.Chunk> responseStream, ServerCallContext context)
    {
        stock.MustExist(request.Number);
        byte[] sheet = Stock.DataSheet(request.Number);
        const int size = 64 * 1024;
        for (int at = 0; sheet != null && at < sheet.Length; at += size)
            await responseStream.WriteAsync(new Wire.Chunk { Data = ByteString.CopyFrom(sheet, at, Math.Min(size, sheet.Length - at)) }, context.CancellationToken);
    }
}

public class PickListService(Stock stock, PickLists lists) : Wire.PickListApi.PickListApiBase
{
    public override Task<Wire.PickListRef> Open(Wire.OpenRequest request, ServerCallContext context) =>
        Task.FromResult(new Wire.PickListRef { Id = lists.Open(request.Customer) });

    public override Task<Empty> Add(Wire.AddRequest request, ServerCallContext context) =>
        Task.FromResult(lists.Use(request.Id, list =>
        {
            stock.Hold(request.Number, request.Quantity);
            list.Lines.Add((request.Number, request.Quantity));
            return new Empty();
        }));

    public override Task<Wire.PickSummary> Summary(Wire.PickListRef request, ServerCallContext context) =>
        Task.FromResult(lists.Use(request.Id, list => Convert.ToWire(lists.Summary(list))));

    public override Task<Wire.ReservationList> Commit(Wire.PickListRef request, ServerCallContext context) =>
        Task.FromResult(lists.Use(request.Id, list =>
        {
            var reply = new Wire.ReservationList();
            foreach (var (number, quantity) in list.Lines) reply.Reservations.Add(Convert.ToWire(stock.Convert(number, quantity, context.User())));
            return reply;
        }, close: true));

    public override Task<Empty> Discard(Wire.PickListRef request, ServerCallContext context) =>
        Task.FromResult(lists.Use(request.Id, list =>
        {
            foreach (var (number, quantity) in list.Lines) stock.Release(number, quantity);
            return new Empty();
        }, close: true));
}

/// <summary>
/// What the client may know about a failure. .NET Remoting serialized the exception object with its stack trace;
/// here an exception of the domain becomes a status code with the fields the client needs, anything else stays on the server.
/// </summary>
public class Errors(ILogger<Errors> log) : Interceptor
{
    public override async Task<TResponse> UnaryServerHandler<TRequest, TResponse>(TRequest request, ServerCallContext context, UnaryServerMethod<TRequest, TResponse> continuation)
    {
        try { return await continuation(request, context); }
        catch (Exception e) when (Known(e) is { } known) { throw known; }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogError(e, "{Method} failed", context.Method);
            throw new RpcException(new Status(StatusCode.Internal, "The warehouse could not handle the call."));
        }
    }

    public override async Task ServerStreamingServerHandler<TRequest, TResponse>(TRequest request, IServerStreamWriter<TResponse> responseStream, ServerCallContext context, ServerStreamingServerMethod<TRequest, TResponse> continuation)
    {
        try { await continuation(request, responseStream, context); }
        catch (Exception e) when (Known(e) is { } known) { throw known; }
    }

    private static RpcException Known(Exception e) => e switch
    {
        InsufficientStockException stock => new RpcException(new Status(StatusCode.FailedPrecondition, stock.Message), new Metadata
        {
            { "x-error", "insufficient-stock" }, { "x-number", stock.Number }, { "x-requested", stock.Requested.ToString() }, { "x-available", stock.Available.ToString() },
        }),
        InvalidInputException input => new RpcException(new Status(StatusCode.InvalidArgument, input.Message), new Metadata { { "x-param", input.Parameter } }),
        PickListGoneException gone => new RpcException(new Status(StatusCode.NotFound, gone.Message), new Metadata { { "x-error", "pick-list-gone" } }),
        _ => null,
    };
}

/// <summary>
/// Audit used to be a [OneWay] method: the server worked on it while the client had long moved on.
/// Here the call puts the entry into a queue and returns; one writer takes the entries out in the order they came.
/// </summary>
public class AuditLog : BackgroundService
{
    private readonly Channel<string> queue = Channel.CreateUnbounded<string>();
    private readonly List<string> trail = [];
    private readonly int delay = Settings.Int("AUDIT_DELAY_MS", 1000);

    public void Queue(string user, string text) => queue.Writer.TryWrite(user + ": " + text);

    public string[] Trail()
    {
        lock (trail) return trail.ToArray();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (string entry in queue.Reader.ReadAllAsync(stoppingToken))
        {
            await Task.Delay(delay, stoppingToken); // stands for the log on a file share
            lock (trail) trail.Add(entry);
        }
    }
}
