using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace Dispatch
{
    /// <summary>
    /// Order files arrive in "inbox". Each becomes a dispatch list in "outbox" and one line in the ledger.
    /// Input:  OrderNo;Customer;Quantity;UnitPrice      Output:  OrderNo;Customer;Total  and a closing SUMME line.
    /// </summary>
    internal sealed class Processor
    {
        private readonly string _inbox, _work, _outbox, _archive, _rejected, _ledger;
        private readonly int _workPerLine;

        public Processor(string root, int workPerLineMilliseconds)
        {
            _inbox = Path.Combine(root, "inbox");
            _work = Path.Combine(root, "work");
            _outbox = Path.Combine(root, "outbox");
            _archive = Path.Combine(root, "archive");
            _rejected = Path.Combine(root, "rejected");
            _ledger = Path.Combine(root, "ledger.csv");
            _workPerLine = workPerLineMilliseconds;
            foreach (var folder in new[] { _inbox, _work, _outbox, _archive, _rejected }) Directory.CreateDirectory(folder);
        }

        public void ProcessInbox(Func<bool> stopping)
        {
            // The file names carry the running number of the ERP export; the ledger has to follow it.
            foreach (var file in Directory.GetFiles(_inbox, "*.csv"))
            {
                if (stopping()) return;
                var name = Path.GetFileName(file);
                var work = Path.Combine(_work, name);
                try
                {
                    File.Move(file, work);
                }
                catch (IOException)
                {
                    continue; // the sender is still writing the file: next time
                }

                try
                {
                    ProcessFile(work, name);
                }
                catch (FormatException ex)
                {
                    Replace(work, Path.Combine(_rejected, name));
                    File.WriteAllText(Path.Combine(_rejected, name + ".error.txt"), ex.Message);
                }
            }
        }

        private void ProcessFile(string work, string name)
        {
            var rows = new List<string[]>();
            var totals = new List<decimal>();
            var lines = File.ReadAllLines(work, Encoding.Default);
            for (var i = 0; i < lines.Length; i++)
            {
                if (lines[i].Trim().Length == 0) continue;
                var fields = lines[i].Split(';');
                if (fields.Length != 4) throw new FormatException("Line " + (i + 1) + ": expected 4 fields, found " + fields.Length + ".");
                if (!int.TryParse(fields[2], out var quantity)) throw new FormatException("Line " + (i + 1) + ": '" + fields[2] + "' is not a quantity.");
                if (!decimal.TryParse(fields[3], NumberStyles.Number, CultureInfo.CurrentCulture, out var price)) throw new FormatException("Line " + (i + 1) + ": '" + fields[3] + "' is not a price.");
                rows.Add(fields);
                totals.Add(quantity * price);
            }

            decimal sum = 0;
            using (var writer = new StreamWriter(Path.Combine(_outbox, Path.GetFileNameWithoutExtension(name) + ".out.csv"), false, Encoding.Default))
            {
                for (var i = 0; i < rows.Count; i++)
                {
                    Thread.Sleep(_workPerLine);
                    writer.WriteLine(rows[i][0] + ";" + rows[i][1] + ";" + totals[i].ToString("N2"));
                    sum += totals[i];
                }
                writer.WriteLine("SUMME;;" + sum.ToString("N2"));
            }

            var number = File.Exists(_ledger) ? File.ReadAllLines(_ledger).Length + 1 : 1;
            File.AppendAllText(_ledger, number + ";" + name + ";" + rows.Count + ";" + sum.ToString("N2") + Environment.NewLine, Encoding.Default);
            Replace(work, Path.Combine(_archive, name));
        }

        private static void Replace(string from, string to)
        {
            if (File.Exists(to)) File.Delete(to);
            File.Move(from, to);
        }
    }
}
