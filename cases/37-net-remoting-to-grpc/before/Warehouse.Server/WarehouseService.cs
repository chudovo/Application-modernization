using System;
using System.Collections.Generic;
using System.Threading;
using Warehouse.Contracts;

namespace Warehouse.Server
{
    /// <summary>
    /// The one object every client talks to. Registered as a singleton: its fields are the state of the warehouse.
    /// </summary>
    public class WarehouseService : MarshalByRefObject, IWarehouse
    {
        private class Item
        {
            public string Number, Name, Remark;
            public decimal Price;
            public int Stock, Reserved, Held, PackSize;
            public DateTime AvailableFrom;
            public string[] Components;
        }

        private readonly object sync = new object();
        private readonly Dictionary<string, Item> items = new Dictionary<string, Item>();
        private readonly List<string> order = new List<string>();
        private readonly List<Reservation> reservations = new List<Reservation>();
        private readonly List<IStockListener> listeners = new List<IStockListener>();
        private readonly List<string> trail = new List<string>();
        private int nextReservation = 1;
        private readonly int slowSeconds = Program.Setting("SLOW_SECONDS", 8);
        private readonly int auditDelay = Program.Setting("AUDIT_DELAY_MS", 1000);

        public WarehouseService()
        {
            Put("A-100", "Hex bolt M8x40", 10.50m, 30, 1, new DateTime(2027, 3, 1), null, null);
            Put("A-200", "Washer M8", 0.0375m, 5000, 1, new DateTime(2026, 1, 15), "", null);
            Put("A-300", "Anchor set", 19.99m, 5, 5, new DateTime(2026, 6, 1), "Order in packs of 5", null);
            Put("B-500", "Fastening kit", 24.90m, 12, 1, new DateTime(2026, 6, 1), null, new[] { "A-100", "A-200" });
            Put("A-666", "Legacy part", 3.20m, 40, 0, new DateTime(2026, 1, 1), null, null);
            Put("A-700", "Valve, priced by the ERP system", 87.00m, 20, 1, new DateTime(2026, 1, 1), null, null);
            Put("A-900", "Pump P-9", 1249.00m, 3, 1, new DateTime(2026, 1, 1), null, null);
            for (int i = 1; i <= 40; i++)
                Put("S-" + i.ToString("000"), "Screw 4x" + (10 + i * 5), 0.10m + i * 0.01m, 1000, 1, new DateTime(2026, 1, 1), null, null);
        }

        /// <summary>null: the singleton never expires. Without this override it is replaced by a new, empty one after five idle minutes.</summary>
        public override object InitializeLifetimeService()
        {
            return null;
        }

        private void Put(string number, string name, decimal price, int stock, int packSize, DateTime from, string remark, string[] components)
        {
            Item item = new Item();
            item.Number = number; item.Name = name; item.Price = price; item.Stock = stock; item.PackSize = packSize;
            item.AvailableFrom = from; item.Remark = remark; item.Components = components;
            items[number] = item;
            order.Add(number);
        }

        private static Article ToArticle(Item item)
        {
            Article article;
            if (item.Components != null)
            {
                BundleArticle bundle = new BundleArticle();
                bundle.Components = item.Components;
                article = bundle;
            }
            else article = new Article();
            article.Number = item.Number;
            article.Name = item.Name;
            article.Price = item.Price;
            article.Available = item.Stock - item.Reserved - item.Held;
            article.AvailableFrom = item.AvailableFrom;
            article.Remark = item.Remark;
            return article;
        }

        private Item Known(string number)
        {
            Item item;
            if (number == null || !items.TryGetValue(number, out item)) throw new ArgumentException("Unknown article " + number + ".", "number");
            return item;
        }

        public Article Find(string number)
        {
            lock (sync)
            {
                Item item;
                return number != null && items.TryGetValue(number, out item) ? ToArticle(item) : null;
            }
        }

        public Article[] Search(string text, int max, out int total)
        {
            lock (sync)
            {
                List<Article> found = new List<Article>();
                total = 0;
                foreach (string number in order)
                {
                    Item item = items[number];
                    if (item.Name.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0 && item.Number.IndexOf(text, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    total++;
                    if (found.Count < max) found.Add(ToArticle(item));
                }
                return found.ToArray();
            }
        }

        public decimal Quote(string number, int quantity)
        {
            decimal price;
            lock (sync)
            {
                Item item = Known(number);
                if (quantity <= 0) throw new ArgumentException("The quantity must be positive.", "quantity");
                if (quantity % item.PackSize != 0) throw new ArgumentException(number + " is sold in packs of " + item.PackSize + ".", "quantity");
                price = item.Price;
            }
            if (number == "A-700") Thread.Sleep(slowSeconds * 1000); // stands for the price lookup in the ERP system, which sometimes takes this long
            decimal discount = quantity >= 1000 ? 0.90m : quantity >= 100 ? 0.95m : 1m;
            return Math.Round(price * quantity * discount, 2, MidpointRounding.AwayFromZero);
        }

        public Reservation Reserve(string number, int quantity)
        {
            Reservation reservation;
            int available;
            lock (sync)
            {
                Item item = Known(number);
                if (quantity <= 0) throw new ArgumentException("The quantity must be positive.", "quantity");
                available = item.Stock - item.Reserved - item.Held;
                if (available < quantity) throw new InsufficientStockException(number, quantity, available);
                item.Reserved += quantity;
                available -= quantity;
                reservation = Book(number, quantity);
            }
            Notify(number, available);
            return reservation;
        }

        private Reservation Book(string number, int quantity)
        {
            Reservation reservation = new Reservation();
            reservation.Number = nextReservation++;
            reservation.Article = number;
            reservation.Quantity = quantity;
            reservation.ReservedBy = CurrentUser.Name ?? "";
            reservation.At = DateTime.UtcNow;
            reservations.Add(reservation);
            return reservation;
        }

        public Reservation[] Reservations()
        {
            lock (sync) return reservations.ToArray();
        }

        public IPickList OpenPickList(string customer)
        {
            // A MarshalByRefObject as a return value: the client receives a reference, the object stays here.
            return new PickList(this, customer);
        }

        internal void Hold(string number, int quantity)
        {
            int available;
            lock (sync)
            {
                Item item = Known(number);
                if (quantity <= 0) throw new ArgumentException("The quantity must be positive.", "quantity");
                available = item.Stock - item.Reserved - item.Held;
                if (available < quantity) throw new InsufficientStockException(number, quantity, available);
                item.Held += quantity;
                available -= quantity;
            }
            Notify(number, available);
        }

        internal void Release(string number, int quantity)
        {
            int available;
            lock (sync)
            {
                Item item = items[number];
                item.Held -= quantity;
                available = item.Stock - item.Reserved - item.Held;
            }
            Notify(number, available);
        }

        internal Reservation Convert(string number, int quantity)
        {
            lock (sync)
            {
                Item item = items[number];
                item.Held -= quantity;
                item.Reserved += quantity;
                return Book(number, quantity);
            }
        }

        public void Subscribe(IStockListener listener)
        {
            lock (sync) listeners.Add(listener);
        }

        public void Unsubscribe(IStockListener listener)
        {
            lock (sync) listeners.Remove(listener);
        }

        private void Notify(string number, int available)
        {
            IStockListener[] current;
            lock (sync) current = listeners.ToArray();
            foreach (IStockListener listener in current)
            {
                try
                {
                    listener.Changed(number, available); // a call from the server to the client, answered before Reserve returns
                }
                catch (Exception)
                {
                    lock (sync) listeners.Remove(listener); // the client has gone without unsubscribing
                }
            }
        }

        public void Audit(string text)
        {
            if (text == null) throw new ArgumentNullException("text");
            string user = CurrentUser.Name ?? "";
            Thread.Sleep(auditDelay); // stands for the log on a file share
            lock (sync) trail.Add(user + ": " + text);
        }

        public string[] AuditTrail()
        {
            lock (sync) return trail.ToArray();
        }

        public byte[] DataSheet(string number)
        {
            lock (sync) Known(number);
            if (number != "A-900") return null;
            byte[] sheet = new byte[6000000]; // stands for a scanned PDF
            for (int i = 0; i < sheet.Length; i++) sheet[i] = (byte)((i * 31 + i / 7) % 251);
            return sheet;
        }
    }
}
