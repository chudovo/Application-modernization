using System;

namespace Warehouse.Contracts
{
    /// <summary>The warehouse as the desktop client has called it since 2008.</summary>
    public interface IWarehouse
    {
        /// <summary>The article, or null when the number is unknown.</summary>
        Article Find(string number);

        Article[] Search(string text, int max, out int total);

        /// <summary>Price of a quantity, volume discount included, rounded to cents.</summary>
        decimal Quote(string number, int quantity);

        /// <exception cref="InsufficientStockException">less stock than requested</exception>
        Reservation Reserve(string number, int quantity);

        Reservation[] Reservations();

        /// <summary>A pick list that lives on the server. The client holds a reference to it.</summary>
        IPickList OpenPickList(string customer);

        void Subscribe(IStockListener listener);
        void Unsubscribe(IStockListener listener);

        /// <summary>Returns at once. The caller never learns whether the entry was written.</summary>
#if NET48
        [System.Runtime.Remoting.Messaging.OneWay]
#endif
        void Audit(string text);

        string[] AuditTrail();

        byte[] DataSheet(string number);
    }

    public interface IPickList
    {
        string Customer { get; }
        void Add(string number, int quantity);
        PickSummary Summary();
        decimal Total { get; }
        Reservation[] Commit();
        void Discard();
    }

    public interface IStockListener
    {
        void Changed(string number, int available);
    }
}
