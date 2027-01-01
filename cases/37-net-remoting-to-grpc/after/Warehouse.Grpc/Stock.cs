using System.Threading.Channels;
using Warehouse.Contracts;

namespace Warehouse.Grpc;

/// <summary>Bad input from the caller. Becomes INVALID_ARGUMENT and, in the client, an ArgumentException again.</summary>
public class InvalidInputException(string message, string parameter) : Exception(message)
{
    public string Parameter { get; } = parameter;
}

/// <summary>The state of the warehouse: what the fields of the remoted singleton were. One instance per process.</summary>
public class Stock
{
    private class Item
    {
        public string Number, Name, Remark;
        public decimal Price;
        public int Stock, Reserved, Held, PackSize;
        public DateTime AvailableFrom;
        public string[] Components;
        public int Available => Stock - Reserved - Held;
    }

    public sealed class Subscription(Stock stock, Channel<(string Number, int Available)> channel) : IDisposable
    {
        internal Channel<(string Number, int Available)> Channel { get; } = channel;
        public ChannelReader<(string Number, int Available)> Changes => Channel.Reader;
        public void Dispose() { lock (stock.sync) stock.subscriptions.Remove(this); }
    }

    private readonly object sync = new();
    private readonly Dictionary<string, Item> items = [];
    private readonly List<string> order = [];
    private readonly List<Reservation> reservations = [];
    private readonly List<Subscription> subscriptions = [];
    private int nextReservation = 1;
    private readonly TimeSpan slow = TimeSpan.FromSeconds(Settings.Int("SLOW_SECONDS", 8));

    public Stock()
    {
        Put("A-100", "Hex bolt M8x40", 10.50m, 30, 1, new DateTime(2027, 3, 1), null, null);
        Put("A-200", "Washer M8", 0.0375m, 5000, 1, new DateTime(2026, 1, 15), "", null);
        Put("A-300", "Anchor set", 19.99m, 5, 5, new DateTime(2026, 6, 1), "Order in packs of 5", null);
        Put("B-500", "Fastening kit", 24.90m, 12, 1, new DateTime(2026, 6, 1), null, ["A-100", "A-200"]);
        Put("A-666", "Legacy part", 3.20m, 40, 0, new DateTime(2026, 1, 1), null, null);
        Put("A-700", "Valve, priced by the ERP system", 87.00m, 20, 1, new DateTime(2026, 1, 1), null, null);
        Put("A-900", "Pump P-9", 1249.00m, 3, 1, new DateTime(2026, 1, 1), null, null);
        for (int i = 1; i <= 40; i++)
            Put("S-" + i.ToString("000"), "Screw 4x" + (10 + i * 5), 0.10m + i * 0.01m, 1000, 1, new DateTime(2026, 1, 1), null, null);
    }

    private void Put(string number, string name, decimal price, int stock, int packSize, DateTime from, string remark, string[] components)
    {
        items[number] = new Item { Number = number, Name = name, Price = price, Stock = stock, PackSize = packSize, AvailableFrom = from, Remark = remark, Components = components };
        order.Add(number);
    }

    private static Article ToArticle(Item item)
    {
        Article article = item.Components != null ? new BundleArticle { Components = item.Components } : new Article();
        article.Number = item.Number;
        article.Name = item.Name;
        article.Price = item.Price;
        article.Available = item.Available;
        article.AvailableFrom = item.AvailableFrom;
        article.Remark = item.Remark;
        return article;
    }

    private Item Known(string number) =>
        items.TryGetValue(number, out Item item) ? item : throw new InvalidInputException("Unknown article " + number + ".", "number");

    public Article Find(string number)
    {
        lock (sync) return items.TryGetValue(number, out Item item) ? ToArticle(item) : null;
    }

    public Article[] Search(string text, int max, out int total)
    {
        lock (sync)
        {
            var found = order.Select(number => items[number])
                .Where(item => item.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || item.Number.Contains(text, StringComparison.OrdinalIgnoreCase))
                .ToList();
            total = found.Count;
            return found.Take(max).Select(ToArticle).ToArray();
        }
    }

    public async Task<decimal> Quote(string number, int quantity, CancellationToken cancel)
    {
        decimal price;
        lock (sync)
        {
            Item item = Known(number);
            if (quantity <= 0) throw new InvalidInputException("The quantity must be positive.", "quantity");
            if (quantity % item.PackSize != 0) throw new InvalidInputException(number + " is sold in packs of " + item.PackSize + ".", "quantity");
            price = item.Price;
        }
        if (number == "A-700") await Task.Delay(slow, cancel); // stands for the price lookup in the ERP system; ends when the caller has given up
        decimal discount = quantity >= 1000 ? 0.90m : quantity >= 100 ? 0.95m : 1m;
        return Math.Round(price * quantity * discount, 2, MidpointRounding.AwayFromZero);
    }

    public Reservation Reserve(string number, int quantity, string user)
    {
        lock (sync)
        {
            Item item = Known(number);
            if (quantity <= 0) throw new InvalidInputException("The quantity must be positive.", "quantity");
            if (item.Available < quantity) throw new InsufficientStockException(number, quantity, item.Available);
            item.Reserved += quantity;
            Notify(item);
            return Book(number, quantity, user);
        }
    }

    private Reservation Book(string number, int quantity, string user)
    {
        var reservation = new Reservation { Number = nextReservation++, Article = number, Quantity = quantity, ReservedBy = user, At = DateTime.UtcNow };
        reservations.Add(reservation);
        return reservation;
    }

    public Reservation[] Reservations()
    {
        lock (sync) return reservations.ToArray();
    }

    public void Hold(string number, int quantity)
    {
        lock (sync)
        {
            Item item = Known(number);
            if (quantity <= 0) throw new InvalidInputException("The quantity must be positive.", "quantity");
            if (item.Available < quantity) throw new InsufficientStockException(number, quantity, item.Available);
            item.Held += quantity;
            Notify(item);
        }
    }

    public void Release(string number, int quantity)
    {
        lock (sync)
        {
            items[number].Held -= quantity;
            Notify(items[number]);
        }
    }

    public Reservation Convert(string number, int quantity, string user)
    {
        lock (sync)
        {
            items[number].Held -= quantity;
            items[number].Reserved += quantity;
            return Book(number, quantity, user);
        }
    }

    public Subscription Subscribe()
    {
        var subscription = new Subscription(this, Channel.CreateBounded<(string, int)>(1024));
        lock (sync) subscriptions.Add(subscription);
        return subscription;
    }

    /// <summary>
    /// Called under the lock, so every subscriber sees the changes in the order they happened. Nothing here waits for a
    /// client: a subscriber that has 1,024 changes unread is cut off and has to subscribe again.
    /// </summary>
    private void Notify(Item item)
    {
        foreach (Subscription subscription in subscriptions.ToArray())
        {
            if (subscription.Channel.Writer.TryWrite((item.Number, item.Available))) continue;
            subscription.Channel.Writer.TryComplete(new InvalidOperationException("The subscriber is too slow."));
            subscriptions.Remove(subscription);
        }
    }

    public static byte[] DataSheet(string number)
    {
        if (number != "A-900") return null;
        byte[] sheet = new byte[6_000_000]; // stands for a scanned PDF
        for (int i = 0; i < sheet.Length; i++) sheet[i] = (byte)((i * 31 + i / 7) % 251);
        return sheet;
    }

    public void MustExist(string number)
    {
        lock (sync) Known(number);
    }
}
