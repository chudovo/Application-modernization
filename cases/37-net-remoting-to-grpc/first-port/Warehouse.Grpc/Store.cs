using Warehouse.Contracts;

namespace Warehouse.FirstPort.Server;

/// <summary>
/// The data of the warehouse. In the first attempt these were fields of the service class, as they had been fields of
/// the remoted object, and every call found an empty warehouse; so they moved here, into a singleton.
/// </summary>
public class Store
{
    public class Item
    {
        public string Number, Name, Remark;
        public decimal Price;
        public int Stock, Reserved, Held, PackSize;
        public DateTime AvailableFrom;
        public string[] Components;
        public int Available => Stock - Reserved - Held;
    }

    public class PickListState
    {
        public string Customer;
        public List<(string Number, int Quantity)> Lines = [];
    }

    public readonly object Sync = new();
    public readonly Dictionary<string, Item> Items = [];
    public readonly List<string> Order = [];
    public readonly List<Reservation> Reservations = [];
    public readonly Dictionary<string, PickListState> PickLists = [];
    public readonly List<string> Trail = [];
    public event Action<string, int> Changed;

    public Store()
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
        Items[number] = new Item { Number = number, Name = name, Price = price, Stock = stock, PackSize = packSize, AvailableFrom = from, Remark = remark, Components = components };
        Order.Add(number);
    }

    public Item Known(string number) =>
        Items.TryGetValue(number, out Item item) ? item : throw new ArgumentException("Unknown article " + number + ".", "number");

    public void Notify(string number, int available) => Changed?.Invoke(number, available);
}
