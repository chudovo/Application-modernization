using System;
using System.Collections.Generic;
using System.Runtime.Remoting;
using Warehouse.Contracts;

namespace Warehouse.Server
{
    /// <summary>
    /// One pick list per client that opened one. It lives as long as its lease: every call renews it,
    /// and when the client stops calling, the object is dropped. Nothing tells the object that this has happened.
    /// </summary>
    public class PickList : MarshalByRefObject, IPickList
    {
        private readonly WarehouseService warehouse;
        private readonly string customer;
        private readonly List<KeyValuePair<string, int>> lines = new List<KeyValuePair<string, int>>();
        private bool closed;

        public PickList(WarehouseService warehouse, string customer)
        {
            this.warehouse = warehouse;
            this.customer = customer;
        }

        public string Customer
        {
            get { return customer; }
        }

        public void Add(string number, int quantity)
        {
            lock (lines)
            {
                Open();
                warehouse.Hold(number, quantity);
                lines.Add(new KeyValuePair<string, int>(number, quantity));
            }
        }

        public PickSummary Summary()
        {
            lock (lines)
            {
                PickSummary summary = new PickSummary();
                summary.Customer = customer;
                Dictionary<string, Article> articles = new Dictionary<string, Article>();
                List<PickLine> result = new List<PickLine>();
                foreach (KeyValuePair<string, int> line in lines)
                {
                    Article article;
                    if (!articles.TryGetValue(line.Key, out article)) articles[line.Key] = article = warehouse.Find(line.Key);
                    PickLine pick = new PickLine();
                    pick.Summary = summary;
                    pick.Article = article;
                    pick.Quantity = line.Value;
                    result.Add(pick);
                    summary.Total += Math.Round(article.Price * line.Value, 2, MidpointRounding.AwayFromZero);
                }
                summary.Lines = result.ToArray();
                return summary;
            }
        }

        public decimal Total
        {
            get { return Summary().Total; }
        }

        public Reservation[] Commit()
        {
            lock (lines)
            {
                Open();
                List<Reservation> result = new List<Reservation>();
                foreach (KeyValuePair<string, int> line in lines) result.Add(warehouse.Convert(line.Key, line.Value));
                Close();
                return result.ToArray();
            }
        }

        public void Discard()
        {
            lock (lines)
            {
                Open();
                foreach (KeyValuePair<string, int> line in lines) warehouse.Release(line.Key, line.Value);
                Close();
            }
        }

        private void Open()
        {
            if (closed) throw new InvalidOperationException("The pick list is closed.");
        }

        private void Close()
        {
            closed = true;
            lines.Clear();
            RemotingServices.Disconnect(this);
        }
    }
}
