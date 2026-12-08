using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Billing
{
    // The file accounting collects every morning. One per day, also when the day had no deliveries.
    internal static class Export
    {
        public static void Write(DateTime day, List<Invoice> invoices)
        {
            Directory.CreateDirectory(Settings.ExportFolder);
            var path = Path.Combine(Settings.ExportFolder, "invoices-" + day.ToString("yyyy-MM-dd") + ".csv");
            using (var writer = new StreamWriter(path))
            {
                writer.WriteLine("number;order;customer;net;vat;gross");
                foreach (var invoice in invoices)
                    writer.WriteLine(string.Join(";", invoice.Number, invoice.OrderId.ToString(), invoice.Customer,
                        Money(invoice.Net), Money(invoice.Vat), Money(invoice.Gross)));
            }
        }

        private static string Money(decimal value)
        {
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }
    }
}
