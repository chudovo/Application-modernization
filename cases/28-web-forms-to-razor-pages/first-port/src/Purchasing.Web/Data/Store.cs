#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Purchasing.Web.Data
{
    public class Supplier
    {
        public int Id { get; set; }
        public string Number { get; set; }
        public string Name { get; set; }
        public string City { get; set; }
        public string Email { get; set; }
        public string Phone { get; set; }
        public string Category { get; set; }
        public string Subcategory { get; set; }
        public string PaymentTerms { get; set; }
        public string Rating { get; set; }
        public decimal CreditLimit { get; set; }
        public string Iban { get; set; }
        public bool Blocked { get; set; }
        public DateTime Changed { get; set; }
        public int Version { get; set; }

        public Supplier Clone()
        {
            return (Supplier)MemberwiseClone();
        }
    }

    public static class Catalog
    {
        public static readonly string[] Categories = { "Werkzeug", "Verpackung", "Bürobedarf", "Dienstleistung" };

        public static readonly string[] PaymentTerms = { "14 Tage netto", "30 Tage netto", "60 Tage netto", "Vorkasse" };

        public static string[] Subcategories(string category)
        {
            switch (category)
            {
                case "Werkzeug": return new[] { "Handwerkzeug", "Elektrowerkzeug", "Messtechnik" };
                case "Verpackung": return new[] { "Kartonagen", "Folien", "Paletten" };
                case "Bürobedarf": return new[] { "Papier", "Toner", "Möbel" };
                case "Dienstleistung": return new[] { "Wartung", "Reinigung", "Transport" };
                default: return new string[0];
            }
        }

        /// <summary>
        /// The ratings a supplier may be given. "A" (preferred) is only for suppliers that are not blocked and have
        /// bank details on record. This is the rule of the purchasing department.
        /// </summary>
        public static string[] RatingsFor(Supplier supplier)
        {
            bool preferredAllowed = supplier != null && !supplier.Blocked && !string.IsNullOrEmpty(supplier.Iban);
            return preferredAllowed ? new[] { "A", "B", "C" } : new[] { "B", "C" };
        }

        public static string RatingText(string rating)
        {
            switch (rating)
            {
                case "A": return "A – bevorzugt";
                case "B": return "B – Standard";
                default: return "C – eingeschränkt";
            }
        }
    }

    /// <summary>Stands in for the database. The case is about the web layer.</summary>
    public static class Store
    {
        private static readonly object Gate = new object();
        private static List<Supplier> _suppliers = Seed();

        public static void Reset()
        {
            lock (Gate) { _suppliers = Seed(); }
        }

        public static Supplier Find(int id)
        {
            lock (Gate)
            {
                Supplier found = _suppliers.FirstOrDefault(s => s.Id == id);
                return found == null ? null : found.Clone();
            }
        }

        public static int Count(bool blockedOnly)
        {
            lock (Gate) { return _suppliers.Count(s => !blockedOnly || s.Blocked); }
        }

        public static List<Supplier> Search(string text, string category, string sortExpression, bool descending)
        {
            List<Supplier> rows;
            lock (Gate) { rows = _suppliers.Select(s => s.Clone()).ToList(); }

            CompareInfo compare = CultureInfo.CurrentCulture.CompareInfo;
            if (!string.IsNullOrEmpty(text))
            {
                rows = rows.Where(s => compare.IndexOf(s.Name, text, CompareOptions.IgnoreCase) >= 0
                                    || compare.IndexOf(s.City, text, CompareOptions.IgnoreCase) >= 0
                                    || compare.IndexOf(s.Number, text, CompareOptions.IgnoreCase) >= 0).ToList();
            }
            if (!string.IsNullOrEmpty(category))
            {
                rows = rows.Where(s => s.Category == category).ToList();
            }

            Comparison<Supplier> order;
            switch (sortExpression)
            {
                case "Name": order = (a, b) => compare.Compare(a.Name, b.Name, CompareOptions.IgnoreCase); break;
                case "City": order = (a, b) => compare.Compare(a.City, b.City, CompareOptions.IgnoreCase); break;
                case "CreditLimit": order = (a, b) => a.CreditLimit.CompareTo(b.CreditLimit); break;
                default: order = (a, b) => a.Id.CompareTo(b.Id); break;
            }
            // The number breaks ties, so that the order is the same on every request.
            rows.Sort((a, b) =>
            {
                int result = order(a, b);
                if (descending) result = -result;
                return result != 0 ? result : a.Id.CompareTo(b.Id);
            });
            return rows;
        }

        public static Supplier Insert(Supplier supplier)
        {
            lock (Gate)
            {
                Supplier stored = supplier.Clone();
                stored.Id = _suppliers.Count == 0 ? 1 : _suppliers.Max(s => s.Id) + 1;
                stored.Number = "L-" + (10000 + stored.Id).ToString(CultureInfo.InvariantCulture);
                stored.Version = 1;
                stored.Changed = DateTime.Today;
                _suppliers.Add(stored);
                return stored.Clone();
            }
        }

        /// <summary>Stores the supplier if nobody changed it since <paramref name="expectedVersion"/> was read.</summary>
        public static bool Update(Supplier supplier, int expectedVersion)
        {
            lock (Gate)
            {
                int index = _suppliers.FindIndex(s => s.Id == supplier.Id);
                if (index < 0 || _suppliers[index].Version != expectedVersion) return false;
                Supplier stored = supplier.Clone();
                stored.Version = expectedVersion + 1;
                stored.Changed = DateTime.Today;
                _suppliers[index] = stored;
                return true;
            }
        }

        /// <summary>Blocks or releases a supplier. A blocked supplier cannot stay "preferred".</summary>
        public static Supplier ToggleBlocked(int id)
        {
            lock (Gate)
            {
                Supplier stored = _suppliers.FirstOrDefault(s => s.Id == id);
                if (stored == null) return null;
                stored.Blocked = !stored.Blocked;
                if (stored.Blocked && stored.Rating == "A") stored.Rating = "B";
                stored.Version++;
                stored.Changed = DateTime.Today;
                return stored.Clone();
            }
        }

        public static void Delete(int id)
        {
            lock (Gate) { _suppliers.RemoveAll(s => s.Id == id); }
        }

        private static List<Supplier> Seed()
        {
            string[] names =
            {
                "Albrecht Werkzeugbau GmbH", "Bergmann & Söhne KG", "Clausen Verpackungen GmbH", "Dörfler Bürotechnik",
                "Eisenwerk Fuchs AG", "Falkenberg Logistik GmbH", "Gärtner Messtechnik", "Hansa Kartonagen GmbH",
                "Ilmenau Präzision GmbH", "Jäger Industriebedarf", "Köhler & Partner", "Lindner Folien GmbH",
                "Müller Maschinenbau GmbH", "Nordpack GmbH", "Österle Reinigungsservice", "Petersen Paletten KG",
                "Quast Elektrowerkzeuge", "Richter Büromöbel GmbH", "Schäfer Transporte", "Thalheim Toner & Papier",
                "Ulmer Wartungsdienst GmbH", "Vogel Handwerkzeug", "Weiß Verpackungstechnik", "Xaver Huber GmbH",
                "Yildiz Gebäudeservice", "Zeller Papiergroßhandel", "Ahlers Schraubtechnik GmbH", "Brandt Fördertechnik",
                "Cordes Bürobedarf", "Diekmann Kartonagen", "Engel Spedition GmbH", "Friedrich Messgeräte",
                "Großmann Folienwerk", "Hartmann Werkzeuge GmbH", "Immel Wartung & Service", "Jansen Toner-Service",
                "Kruse Palettenhandel GmbH"
            };
            string[] cities = { "Hamburg", "München", "Köln", "Leipzig", "Nürnberg", "Bremen", "Düsseldorf", "Würzburg" };

            var list = new List<Supplier>();
            for (int i = 0; i < names.Length; i++)
            {
                int id = i + 1;
                string category = Catalog.Categories[i % Catalog.Categories.Length];
                bool blocked = id % 6 == 0;
                string iban = id % 5 == 0 ? "" : "DE" + (10 + id).ToString(CultureInfo.InvariantCulture) + "5001051700000" + (10000 + id * 37).ToString(CultureInfo.InvariantCulture);
                list.Add(new Supplier
                {
                    Id = id,
                    Number = "L-" + (10000 + id).ToString(CultureInfo.InvariantCulture),
                    Name = names[i],
                    City = cities[(i * 3) % cities.Length],
                    Email = "einkauf@lieferant" + id.ToString(CultureInfo.InvariantCulture) + ".example",
                    Phone = id % 4 == 0 ? "" : "0" + (30 + id).ToString(CultureInfo.InvariantCulture) + " 55" + (1000 + id * 11).ToString(CultureInfo.InvariantCulture),
                    Category = category,
                    Subcategory = Catalog.Subcategories(category)[i % 3],
                    PaymentTerms = Catalog.PaymentTerms[i % 3],
                    Rating = blocked ? "C" : (id % 7 == 0 && iban != "" ? "A" : "B"),
                    CreditLimit = 500m * (id % 7 + 1) + (id % 3 == 0 ? 0.5m : 0m),
                    Iban = iban,
                    Blocked = blocked,
                    Changed = new DateTime(2026, 1, 1).AddDays(id * 3),
                    Version = 1
                });
            }
            return list;
        }
    }
}
