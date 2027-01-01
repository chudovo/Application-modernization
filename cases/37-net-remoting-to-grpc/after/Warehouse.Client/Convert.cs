using System;
using System.Linq;
using Google.Protobuf.WellKnownTypes;
using Warehouse.Contracts;

namespace Warehouse.Client
{
    /// <summary>Between the types of Warehouse.Contracts and the messages of warehouse.proto. Used by the client and by the server.</summary>
    public static class Convert
    {
        public static Wire.Decimal ToWire(decimal value)
        {
            int[] bits = decimal.GetBits(value);
            if (bits[2] != 0 || bits[1] < 0) throw new OverflowException(value + " has more digits than a 64-bit integer holds.");
            long unscaled = ((long)bits[1] << 32) | (uint)bits[0];
            return new Wire.Decimal { Unscaled = bits[3] < 0 ? -unscaled : unscaled, Scale = (uint)((bits[3] >> 16) & 0xFF) };
        }

        public static decimal FromWire(Wire.Decimal value)
        {
            if (value == null) return 0m;
            ulong digits = (ulong)Math.Abs(value.Unscaled);
            return new decimal((int)(digits & 0xFFFFFFFF), (int)(digits >> 32), 0, value.Unscaled < 0, (byte)value.Scale);
        }

        public static Wire.Date ToWire(DateTime day)
        {
            return new Wire.Date { Year = day.Year, Month = day.Month, Day = day.Day };
        }

        public static DateTime FromWire(Wire.Date day)
        {
            return new DateTime(day.Year, day.Month, day.Day); // Kind is Unspecified, as it was
        }

        public static Wire.Article ToWire(Article article)
        {
            var wire = new Wire.Article
            {
                Number = article.Number,
                Name = article.Name,
                Price = ToWire(article.Price),
                Available = article.Available,
                AvailableFrom = ToWire(article.AvailableFrom),
            };
            if (article.Remark != null) wire.Remark = article.Remark;
            if (article is BundleArticle bundle)
            {
                wire.Bundle = new Wire.Bundle();
                wire.Bundle.Components.AddRange(bundle.Components);
            }
            return wire;
        }

        public static Article FromWire(Wire.Article wire)
        {
            if (wire == null) return null;
            Article article = wire.Bundle != null ? new BundleArticle { Components = wire.Bundle.Components.ToArray() } : new Article();
            article.Number = wire.Number;
            article.Name = wire.Name;
            article.Price = FromWire(wire.Price);
            article.Available = wire.Available;
            article.AvailableFrom = FromWire(wire.AvailableFrom);
            article.Remark = wire.HasRemark ? wire.Remark : null;
            return article;
        }

        public static Wire.Reservation ToWire(Reservation reservation)
        {
            return new Wire.Reservation
            {
                Number = reservation.Number,
                Article = reservation.Article,
                Quantity = reservation.Quantity,
                ReservedBy = reservation.ReservedBy,
                At = Timestamp.FromDateTime(reservation.At), // a moment, taken with DateTime.UtcNow
            };
        }

        public static Reservation FromWire(Wire.Reservation wire)
        {
            return new Reservation
            {
                Number = wire.Number,
                Article = wire.Article,
                Quantity = wire.Quantity,
                ReservedBy = wire.ReservedBy,
                At = wire.At.ToDateTime(),
            };
        }

        public static Wire.PickSummary ToWire(PickSummary summary)
        {
            var wire = new Wire.PickSummary { Customer = summary.Customer, Total = ToWire(summary.Total) };
            var articles = summary.Lines.Select(line => line.Article).Distinct().ToList();
            wire.Articles.AddRange(articles.Select(ToWire));
            wire.Lines.AddRange(summary.Lines.Select(line => new Wire.PickLine { Article = articles.IndexOf(line.Article), Quantity = line.Quantity }));
            return wire;
        }

        public static PickSummary FromWire(Wire.PickSummary wire)
        {
            var summary = new PickSummary { Customer = wire.Customer, Total = FromWire(wire.Total) };
            Article[] articles = wire.Articles.Select(FromWire).ToArray();
            summary.Lines = wire.Lines.Select(line => new PickLine { Summary = summary, Article = articles[line.Article], Quantity = line.Quantity }).ToArray();
            return summary;
        }
    }
}
