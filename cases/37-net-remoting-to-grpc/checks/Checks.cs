using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using Warehouse.Contracts;

namespace Warehouse.Checks
{
    internal class CheckFailed : Exception
    {
        public CheckFailed(string message) : base(message) { }
    }

    internal class Check
    {
        public string Id, Title;
        public Func<IWarehouse, string> Run;
    }

    /// <summary>The listener a client passes to Subscribe. Under .NET Remoting the server calls this object over the network.</summary>
    internal class Listener : MarshalByRefObject, IStockListener
    {
        public readonly ConcurrentQueue<KeyValuePair<string, int>> Received = new ConcurrentQueue<KeyValuePair<string, int>>();

        public void Changed(string number, int available)
        {
            Received.Enqueue(new KeyValuePair<string, int>(number, available));
        }

#if NET48
        public override object InitializeLifetimeService() { return null; }
#endif

        public bool Wait(int count, int milliseconds)
        {
            var time = Stopwatch.StartNew();
            while (Received.Count < count && time.ElapsedMilliseconds < milliseconds) Thread.Sleep(5);
            return Received.Count >= count;
        }
    }

    internal static class Checks
    {
        private static readonly int Lease = int.Parse(Environment.GetEnvironmentVariable("LEASE_SECONDS") ?? "300");
        private static readonly int Slow = int.Parse(Environment.GetEnvironmentVariable("SLOW_SECONDS") ?? "8");

        private static void Expect(bool condition, string otherwise)
        {
            if (!condition) throw new CheckFailed(otherwise);
        }

        private static void Same<T>(T expected, T actual, string what)
        {
            if (!Equals(expected, actual)) throw new CheckFailed(what + ": expected " + Show(expected) + ", got " + Show(actual));
        }

        private static string Show(object value)
        {
            if (value == null) return "null";
            if (value is string) return "\"" + value + "\"";
            if (value is DateTime) return ((DateTime)value).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            return System.Convert.ToString(value, CultureInfo.InvariantCulture);
        }

        private static T Throws<T>(Action action, string what) where T : Exception
        {
            try { action(); }
            catch (T e) { return e; }
            catch (Exception e) { throw new CheckFailed(what + ": expected " + typeof(T).Name + ", got " + e.GetType().Name + " (" + e.Message.Replace("\r", "").Replace("\n", " ") + ")"); }
            throw new CheckFailed(what + ": expected " + typeof(T).Name + ", nothing was thrown");
        }

        /// <summary>The list no longer exists: a RemotingException before, a PickListGoneException after.</summary>
        private static bool Gone(Exception e)
        {
            return e is PickListGoneException || e.GetType().FullName == "System.Runtime.Remoting.RemotingException";
        }

        private static Check C(string id, string title, Action<IWarehouse> run)
        {
            return new Check { Id = id, Title = title, Run = w => { run(w); return null; } };
        }

        private static Check N(string id, string title, Func<IWarehouse, string> run)
        {
            return new Check { Id = id, Title = title, Run = run };
        }

        public static List<Check> All()
        {
            return new List<Check>
            {
                C("A1", "an article arrives with its fields", w =>
                {
                    Article a = w.Find("A-300");
                    Expect(a != null, "no article");
                    Same("Anchor set", a.Name, "name");
                    Same(19.99m, a.Price, "price");
                    Same(5, a.Available, "available");
                    Same("Order in packs of 5", a.Remark, "remark");
                }),
                C("A2", "a search returns the first hits and, as an out parameter, how many there are", w =>
                {
                    int total;
                    Article[] found = w.Search("screw", 10, out total);
                    Same(10, found.Length, "hits returned");
                    Same(40, total, "total");
                    Same("S-001", found[0].Number, "first hit");
                    Article[] none = w.Search("nothing like this", 10, out total);
                    Expect(none != null && none.Length == 0 && total == 0, "a search without hits must return an empty array and 0");
                }),
                C("A3", "a quote applies the volume discount and rounds half a cent up", w =>
                {
                    Same(0.23m, w.Quote("A-200", 6), "6 x 0.0375");
                    Same(99.95m, w.Quote("A-300", 5), "5 x 19.99");
                    Same(10.45m, w.Quote("S-001", 100), "100 x 0.11 less 5 %");
                    Same(99.00m, w.Quote("S-001", 1000), "1000 x 0.11 less 10 %");
                }),
                C("A4", "a reservation lowers what is available and carries the moment it was made", w =>
                {
                    Reservation r = w.Reserve("S-003", 10);
                    Same("S-003", r.Article, "article");
                    Same(10, r.Quantity, "quantity");
                    Same(990, w.Find("S-003").Available, "available afterwards");
                    Same(DateTimeKind.Utc, r.At.Kind, "kind of the time stamp");
                    Expect(Math.Abs((DateTime.UtcNow - r.At).TotalMinutes) < 5, "time stamp " + Show(r.At) + " is not now");
                    Expect(w.Reservations().Any(x => x.Article == "S-003" && x.Quantity == 10), "the reservation is not in the list of reservations");
                }),
                C("A5", "a pick list on the server: lines, total, commit", w =>
                {
                    IPickList list = w.OpenPickList("Miller");
                    Same("Miller", list.Customer, "customer");
                    list.Add("S-004", 3);
                    list.Add("S-005", 2);
                    list.Add("S-004", 1);
                    Same(0.86m, list.Total, "total");
                    PickSummary summary = list.Summary();
                    Same(3, summary.Lines.Length, "lines");
                    Same("S-005", summary.Lines[1].Article.Number, "second line");
                    Same(996, w.Find("S-004").Available, "available while the list holds 4");
                    Reservation[] made = list.Commit();
                    Same(3, made.Length, "reservations made");
                    Same(996, w.Find("S-004").Available, "available after commit");
                    try { list.Add("S-004", 1); }
                    catch (Exception) { return; }
                    throw new CheckFailed("a committed list still accepts lines");
                }),
                C("A6", "50 clients reserve the last 30 pieces at once: 30 succeed", w =>
                {
                    int ok = 0, refused = 0, other = 0;
                    var threads = Enumerable.Range(0, 10).Select(_ => new Thread(() =>
                    {
                        for (int i = 0; i < 5; i++)
                        {
                            try { w.Reserve("A-100", 1); Interlocked.Increment(ref ok); }
                            catch (InsufficientStockException) { Interlocked.Increment(ref refused); }
                            catch (Exception) { Interlocked.Increment(ref other); }
                        }
                    })).ToList();
                    threads.ForEach(t => t.Start());
                    threads.ForEach(t => t.Join());
                    Same(30, ok, "reservations that succeeded");
                    Same(20, refused + other, "reservations that were refused");
                    Same(0, w.Find("A-100").Available, "available afterwards");
                }),

                C("N1", "an unknown article number gives null", w =>
                {
                    Article a = w.Find("X-404");
                    Expect(a == null, "expected null, got an article with number " + Show(a == null ? null : a.Number));
                }),
                C("N2", "a remark nobody wrote is null, a remark somebody cleared is an empty string", w =>
                {
                    Same(null, w.Find("A-100").Remark, "remark of A-100");
                    Same("", w.Find("A-200").Remark, "remark of A-200");
                }),
                C("M1", "a decimal keeps its decimal places: 10.50 is shown as 10.50", w =>
                {
                    Same("10.50", w.Find("A-100").Price.ToString(CultureInfo.InvariantCulture), "price of A-100 as text");
                    Same("0.0375", w.Find("A-200").Price.ToString(CultureInfo.InvariantCulture), "price of A-200 as text");
                    Same("49.80", w.Quote("B-500", 2).ToString(CultureInfo.InvariantCulture), "quote for 2 x 24.90 as text");
                }),
                C("T1", "a calendar day stays the day it is", w =>
                {
                    Same("2027-03-01 00:00", w.Find("A-100").AvailableFrom.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), "A-100 available from");
                }),
                C("P1", "a bundle arrives as a BundleArticle with its components", w =>
                {
                    int total;
                    Article found = w.Search("kit", 10, out total).Single();
                    Expect(found is BundleArticle, "the search returned a " + found.GetType().Name);
                    Same("A-100,A-200", string.Join(",", ((BundleArticle)found).Components), "components");
                    Expect(w.Find("B-500") is BundleArticle, "Find returned a plain Article");
                    Expect(!(w.Find("A-300") is BundleArticle), "a plain article arrived as a bundle");
                }),
                C("G1", "every line of a summary points back to the summary it belongs to", w =>
                {
                    PickSummary summary = Graph(w);
                    Expect(summary.Lines[0].Summary != null, "the back reference is null");
                    Expect(ReferenceEquals(summary.Lines[0].Summary, summary) && ReferenceEquals(summary.Lines[2].Summary, summary), "the back reference points to another object");
                }),
                C("G2", "two lines with the same article share one Article object", w =>
                {
                    PickSummary summary = Graph(w);
                    Same("S-013", summary.Lines[2].Article.Number, "article of the third line");
                    Expect(ReferenceEquals(summary.Lines[0].Article, summary.Lines[2].Article), "the first and the third line hold two copies of S-013");
                    Expect(!ReferenceEquals(summary.Lines[0].Article, summary.Lines[1].Article), "two different articles are one object");
                }),
                C("X1", "too little stock arrives as InsufficientStockException with the figures", w =>
                {
                    InsufficientStockException e = Throws<InsufficientStockException>(() => w.Reserve("A-300", 6), "Reserve(A-300, 6)");
                    Same(5, e.Available, "Available");
                    Same(6, e.Requested, "Requested");
                    Same("A-300", e.Number, "Number");
                    Same("Only 5 of A-300 available, 6 requested.", e.Message, "Message");
                }),
                C("X2", "bad input arrives as ArgumentException with the parameter name", w =>
                {
                    ArgumentException e = Throws<ArgumentException>(() => w.Reserve("S-006", 0), "Reserve(S-006, 0)");
                    Same("quantity", e.ParamName, "ParamName");
                    e = Throws<ArgumentException>(() => w.Quote("A-300", 3), "Quote(A-300, 3)");
                    Expect(e.Message.StartsWith("A-300 is sold in packs of 5."), "message: " + e.Message);
                    e = Throws<ArgumentException>(() => w.Reserve("X-404", 1), "Reserve(X-404, 1)");
                    Same("number", e.ParamName, "ParamName");
                }),
                C("S1", "reservations are numbered one after the other", w =>
                {
                    Reservation first = w.Reserve("S-007", 1), second = w.Reserve("S-007", 1), third = w.Reserve("S-007", 1);
                    Same(first.Number + 1, second.Number, "number of the second reservation");
                    Same(first.Number + 2, third.Number, "number of the third reservation");
                    Reservation[] all = w.Reservations();
                    Same(all.Length, all.Select(r => r.Number).Distinct().Count(), "distinct numbers among " + all.Length + " reservations");
                }),
                C("U1", "the server knows who is calling without a parameter for it", w =>
                {
                    CurrentUser.Name = "anna";
                    Same("anna", w.Reserve("S-008", 1).ReservedBy, "reserved by");
                    CurrentUser.Name = "Jörg Weiß";
                    Same("Jörg Weiß", w.Reserve("S-008", 1).ReservedBy, "reserved by");
                    IPickList list = w.OpenPickList("Schmidt");
                    list.Add("S-008", 1);
                    Same("Jörg Weiß", list.Commit()[0].ReservedBy, "reserved by, through a pick list");
                }),
                C("L1", "a pick list that is used stays alive beyond its idle time", w =>
                {
                    IPickList list = w.OpenPickList("Long");
                    list.Add("S-009", 1);
                    for (int second = 0; second < 2 * Lease + 2; second++)
                    {
                        Thread.Sleep(1000);
                        Same(0.19m, list.Total, "total after " + (second + 1) + " s");
                    }
                    list.Discard();
                    Same(1000, w.Find("S-009").Available, "available after discard");
                }),
                C("L2", "a pick list nobody has used for its idle time no longer exists", w =>
                {
                    IPickList list = w.OpenPickList("Gone");
                    list.Add("S-010", 7);
                    Thread.Sleep((Lease + 3) * 1000);
                    try { decimal total = list.Total; }
                    catch (Exception e) when (Gone(e)) { return; }
                    throw new CheckFailed("the list still answers " + (Lease + 3) + " s after its last use (idle time " + Lease + " s)");
                }),
                N("E1", "subscribe, then reserve at once: the listener is told, 50 times out of 50", w =>
                {
                    int missed = 0;
                    for (int round = 0; round < 50; round++)
                    {
                        var listener = new Listener();
                        w.Subscribe(listener);
                        w.Reserve("S-011", 1);
                        if (!listener.Wait(1, 2000)) missed++;
                        else Same(999 - round, listener.Received.First().Value, "available in the event of round " + (round + 1));
                        w.Unsubscribe(listener);
                    }
                    Expect(missed == 0, "in " + missed + " of 50 rounds the event did not arrive within 2 s");
                    return null;
                }),
                N("E2", "40 reservations from 8 threads: the listener is told 40 times", w =>
                {
                    var listener = new Listener();
                    w.Subscribe(listener);
                    int failed = 0;
                    var threads = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
                    {
                        for (int i = 0; i < 5; i++)
                        {
                            try { w.Reserve("S-012", 1); }
                            catch (Exception) { Interlocked.Increment(ref failed); }
                        }
                    })).ToList();
                    threads.ForEach(t => t.Start());
                    threads.ForEach(t => t.Join());
                    listener.Wait(40, 3000);
                    w.Unsubscribe(listener);
                    int events = listener.Received.Count, distinct = listener.Received.Select(e => e.Value).Distinct().Count();
                    Expect(failed == 0 && events == 40 && distinct == 40, events + " events with " + distinct + " different quantities, " + failed + " reservations failed");
                    return null;
                }),
                N("O1", "Audit returns at once; the entry is written a second later, with the user", w =>
                {
                    CurrentUser.Name = "olga";
                    var time = Stopwatch.StartNew();
                    w.Audit("count started");
                    long took = time.ElapsedMilliseconds;
                    Expect(took < 400, "Audit took " + took + " ms");
                    while (time.ElapsedMilliseconds < 6000 && !w.AuditTrail().Contains("olga: count started")) Thread.Sleep(100);
                    Expect(w.AuditTrail().Contains("olga: count started"), "no entry after 6 s; the trail is: " + string.Join(" | ", w.AuditTrail()));
                    return "returned after " + took + " ms";
                }),
                C("O2", "an Audit call the server cannot handle does not fail the caller", w =>
                {
                    w.Audit(null);
                    w.Find("A-300");
                }),
                N("B1", "a data sheet of 6 MB arrives complete", w =>
                {
                    var time = Stopwatch.StartNew();
                    byte[] sheet = w.DataSheet("A-900");
                    long took = time.ElapsedMilliseconds;
                    Expect(sheet != null, "no data sheet");
                    Same(6000000, sheet.Length, "size");
                    byte[] expected = new byte[6000000];
                    for (int i = 0; i < expected.Length; i++) expected[i] = (byte)((i * 31 + i / 7) % 251);
                    using (SHA256 sha = SHA256.Create())
                        Expect(sha.ComputeHash(sheet).SequenceEqual(sha.ComputeHash(expected)), "the content differs");
                    Expect(w.DataSheet("A-300") == null, "an article without a data sheet must give null");
                    return took + " ms";
                }),

                // Three things the old server did that the finished version does not do, on purpose.
                C("D1", "the stock of a pick list that expired stays held", w =>
                {
                    Same(993, w.Find("S-010").Available, "available of S-010, of which the expired list of L2 held 7");
                }),
                C("D2", "a fault in the server arrives as the exception the server threw, stack trace included", w =>
                {
                    DivideByZeroException e = Throws<DivideByZeroException>(() => w.Quote("A-666", 1), "Quote(A-666, 1)");
                    Expect((e.StackTrace ?? "").Contains("Warehouse"), "no server stack trace");
                }),
                N("D3", "a call the server needs " + Slow + " s for is waited for", w =>
                {
                    var time = Stopwatch.StartNew();
                    decimal quote;
                    try { quote = w.Quote("A-700", 1); }
                    catch (Exception e) { throw new CheckFailed(e.GetType().Name + " after " + time.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s"); }
                    Same(87.00m, quote, "quote");
                    return "answer after " + time.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";
                }),
            };
        }

        private static PickSummary Graph(IWarehouse w)
        {
            IPickList list = w.OpenPickList("Graph");
            list.Add("S-013", 1);
            list.Add("S-014", 2);
            list.Add("S-013", 3);
            PickSummary summary = list.Summary();
            list.Discard();
            return summary;
        }
    }

    internal static class Bench
    {
        public static void Run(IWarehouse w)
        {
            for (int i = 0; i < 300; i++) w.Find("A-300");
            var time = Stopwatch.StartNew();
            for (int i = 0; i < 2000; i++) w.Find("A-300");
            Console.WriteLine("BENCH 2,000 calls of Find, one after the other: " + time.ElapsedMilliseconds + " ms (" + (time.Elapsed.TotalMilliseconds / 2000).ToString("0.000", CultureInfo.InvariantCulture) + " ms a call)");

            int total;
            time.Restart();
            for (int i = 0; i < 500; i++) w.Search("screw", 40, out total);
            Console.WriteLine("BENCH 500 searches with 40 articles each: " + time.ElapsedMilliseconds + " ms");

            time.Restart();
            IPickList list = w.OpenPickList("Bench");
            for (int i = 0; i < 200; i++) list.Add("S-020", 1);
            PickSummary summary = list.Summary();
            list.Discard();
            Console.WriteLine("BENCH a pick list with 200 lines, line by line, and its summary (" + summary.Lines.Length + " lines): " + time.ElapsedMilliseconds + " ms");

            try
            {
                long best = long.MaxValue;
                for (int i = 0; i < 3; i++)
                {
                    time.Restart();
                    w.DataSheet("A-900");
                    best = Math.Min(best, time.ElapsedMilliseconds);
                }
                Console.WriteLine("BENCH the data sheet of 6 MB, best of 3: " + best + " ms");
            }
            catch (Exception e)
            {
                Console.WriteLine("BENCH the data sheet of 6 MB: " + e.GetType().Name);
            }
        }
    }
}
