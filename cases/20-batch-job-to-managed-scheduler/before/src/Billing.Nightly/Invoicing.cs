using System;
using System.Collections.Generic;
using System.Threading;
using Npgsql;
using NpgsqlTypes;

namespace Billing
{
    internal sealed class Invoice
    {
        public string Number;
        public int OrderId;
        public string Customer;
        public decimal Net, Vat, Gross;
    }

    internal static class Invoicing
    {
        private const decimal VatRate = 0.19m;

        public static List<Invoice> InvoiceDay(DateTime day)
        {
            var invoices = new List<Invoice>();
            using (var connection = new NpgsqlConnection(Settings.Database))
            {
                connection.Open();

                var orders = new List<Tuple<int, int, string>>();
                using (var command = new NpgsqlCommand(
                    @"SELECT o.id, o.customer_id, c.name FROM orders o JOIN customers c ON c.id = o.customer_id
                      WHERE o.status = 'delivered' AND o.invoice_id IS NULL AND o.delivered_at::date = @day
                      ORDER BY o.delivered_at, o.id", connection))
                {
                    command.Parameters.Add("day", NpgsqlDbType.Date).Value = day;
                    using (var reader = command.ExecuteReader())
                        while (reader.Read())
                            orders.Add(Tuple.Create(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2)));
                }

                foreach (var order in orders)
                {
                    var invoice = new Invoice { OrderId = order.Item1, Customer = order.Item3 };

                    using (var command = new NpgsqlCommand("SELECT COALESCE(SUM(quantity * unit_price), 0) FROM order_lines WHERE order_id = @order", connection))
                    {
                        command.Parameters.AddWithValue("order", order.Item1);
                        invoice.Net = (decimal)command.ExecuteScalar();
                    }
                    invoice.Vat = Math.Round(invoice.Net * VatRate, 2, MidpointRounding.AwayFromZero);
                    invoice.Gross = invoice.Net + invoice.Vat;
                    invoice.Number = NextNumber(connection, day.Year);

                    int invoiceId;
                    using (var command = new NpgsqlCommand(
                        @"INSERT INTO invoices (number, order_id, customer_id, invoice_day, net, vat, gross)
                          VALUES (@number, @order, @customer, @day, @net, @vat, @gross) RETURNING id", connection))
                    {
                        command.Parameters.AddWithValue("number", invoice.Number);
                        command.Parameters.AddWithValue("order", order.Item1);
                        command.Parameters.AddWithValue("customer", order.Item2);
                        command.Parameters.Add("day", NpgsqlDbType.Date).Value = day;
                        command.Parameters.AddWithValue("net", invoice.Net);
                        command.Parameters.AddWithValue("vat", invoice.Vat);
                        command.Parameters.AddWithValue("gross", invoice.Gross);
                        invoiceId = (int)command.ExecuteScalar();
                    }

                    Thread.Sleep(Settings.OrderDelayMs);

                    using (var command = new NpgsqlCommand("UPDATE orders SET invoice_id = @invoice WHERE id = @order", connection))
                    {
                        command.Parameters.AddWithValue("invoice", invoiceId);
                        command.Parameters.AddWithValue("order", order.Item1);
                        command.ExecuteNonQuery();
                    }

                    invoices.Add(invoice);
                }
            }
            return invoices;
        }

        private static string NextNumber(NpgsqlConnection connection, int year)
        {
            using (var command = new NpgsqlCommand(
                "SELECT COALESCE(MAX(CAST(substr(number, 6) AS integer)), 0) + 1 FROM invoices WHERE number LIKE @prefix", connection))
            {
                command.Parameters.AddWithValue("prefix", year + "-%");
                return year + "-" + ((int)command.ExecuteScalar()).ToString("000000");
            }
        }
    }
}
