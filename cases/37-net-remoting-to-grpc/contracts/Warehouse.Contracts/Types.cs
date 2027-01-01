using System;
using System.Runtime.Serialization;

namespace Warehouse.Contracts
{
    [Serializable]
    public class Article
    {
        public string Number;
        public string Name;
        public decimal Price;
        public int Available;
        /// <summary>A calendar day, no time and no zone.</summary>
        public DateTime AvailableFrom;
        /// <summary>null: nobody has written a remark. "": somebody has cleared it.</summary>
        public string Remark;
    }

    [Serializable]
    public class BundleArticle : Article
    {
        public string[] Components;
    }

    [Serializable]
    public class Reservation
    {
        public int Number;
        public string Article;
        public int Quantity;
        public string ReservedBy;
        public DateTime At;
    }

    [Serializable]
    public class PickSummary
    {
        public string Customer;
        public PickLine[] Lines;
        public decimal Total;
    }

    [Serializable]
    public class PickLine
    {
        /// <summary>The list the line belongs to.</summary>
        public PickSummary Summary;
        /// <summary>Two lines with the same article point to one object.</summary>
        public Article Article;
        public int Quantity;
    }

    [Serializable]
    public class InsufficientStockException : Exception
    {
        public string Number { get; private set; }
        public int Requested { get; private set; }
        public int Available { get; private set; }

        public InsufficientStockException(string number, int requested, int available)
            : base("Only " + available + " of " + number + " available, " + requested + " requested.")
        {
            Number = number; Requested = requested; Available = available;
        }

        protected InsufficientStockException(SerializationInfo info, StreamingContext context) : base(info, context)
        {
            Number = info.GetString("Number");
            Requested = info.GetInt32("Requested");
            Available = info.GetInt32("Available");
        }

        public override void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            base.GetObjectData(info, context);
            info.AddValue("Number", Number);
            info.AddValue("Requested", Requested);
            info.AddValue("Available", Available);
        }
    }

    /// <summary>
    /// New with the gRPC version: the pick list was not used for longer than its idle time and no longer exists.
    /// .NET Remoting reported the same situation as a RemotingException.
    /// </summary>
    [Serializable]
    public class PickListGoneException : Exception
    {
        public PickListGoneException(string message) : base(message) { }
        protected PickListGoneException(SerializationInfo info, StreamingContext context) : base(info, context) { }
    }
}
