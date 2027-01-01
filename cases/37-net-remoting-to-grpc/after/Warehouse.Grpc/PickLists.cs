using System.Collections.Concurrent;
using Warehouse.Contracts;

namespace Warehouse.Grpc;

/// <summary>
/// The pick lists that are open, by id. What the lease did for a remoted object is written out here: every call
/// moves the time of last use, a list nobody has used for the idle time is closed. Closing it gives its stock back,
/// which the lease never did.
/// </summary>
public sealed class PickLists : IDisposable
{
    public sealed class List(string customer)
    {
        public string Customer { get; } = customer;
        public List<(string Number, int Quantity)> Lines { get; } = [];
        public DateTime LastUsed = DateTime.UtcNow;
    }

    private readonly Stock stock;
    private readonly ConcurrentDictionary<string, List> open = new();
    private readonly TimeSpan idle = TimeSpan.FromSeconds(Settings.Int("LEASE_SECONDS", 300));
    private readonly Timer sweep;

    public PickLists(Stock stock)
    {
        this.stock = stock;
        sweep = new Timer(_ => Sweep(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
    }

    public string Open(string customer)
    {
        string id = Guid.NewGuid().ToString("N"); // not guessable: whoever knows the id can use the list
        open[id] = new List(customer);
        return id;
    }

    /// <summary>Runs an action on a list while nobody else touches it.</summary>
    public T Use<T>(string id, Func<List, T> action, bool close = false)
    {
        if (!open.TryGetValue(id, out List list)) throw new PickListGoneException("The pick list no longer exists. It was closed, or it was not used for " + idle.TotalSeconds + " s.");
        lock (list)
        {
            if (!open.ContainsKey(id)) throw new PickListGoneException("The pick list no longer exists.");
            list.LastUsed = DateTime.UtcNow;
            T result = action(list);
            if (close) open.TryRemove(id, out _);
            return result;
        }
    }

    private void Sweep()
    {
        foreach (var (id, list) in open)
        {
            lock (list)
            {
                if (DateTime.UtcNow - list.LastUsed < idle || !open.TryRemove(id, out _)) continue;
                foreach (var (number, quantity) in list.Lines) stock.Release(number, quantity);
            }
        }
    }

    public PickSummary Summary(List list)
    {
        var summary = new PickSummary { Customer = list.Customer };
        var articles = new Dictionary<string, Article>();
        var lines = new List<PickLine>();
        foreach (var (number, quantity) in list.Lines)
        {
            if (!articles.TryGetValue(number, out Article article)) articles[number] = article = stock.Find(number);
            lines.Add(new PickLine { Summary = summary, Article = article, Quantity = quantity });
            summary.Total += Math.Round(article.Price * quantity, 2, MidpointRounding.AwayFromZero);
        }
        summary.Lines = lines.ToArray();
        return summary;
    }

    public void Dispose() => sweep.Dispose();
}
