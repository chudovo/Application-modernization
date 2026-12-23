using System.Diagnostics;

// The list with 20,000 quotes in the database, and a search in it.
public static class Volume
{
    public static int Run(string target)
    {
        const int quotes = 20_000;
        Seed.Reset(quotes - 12);
        if (target == "winforms")
        {
            using var desk = new WinFormsDesk();
            desk.Login("anna");                       // opens the main window, which loads the list
            var times = new List<long>();
            Listing list = null;
            for (var i = 0; i < 5; i++)
            {
                var watch = Stopwatch.StartNew();
                list = desk.List();
                times.Add(watch.ElapsedMilliseconds);
            }
            var search = Stopwatch.StartNew();
            var found = desk.List("fulda");
            Console.WriteLine($"desktop: list of {list.Rows.Count:#,##0} rows ({list.Count}) loaded and shown in {times.Order().ElementAt(2)} ms (median of 5); " +
                              $"refresh and search for 'fulda': {found.Count} in {search.ElapsedMilliseconds} ms");
            return list.Rows.Count == quotes ? 0 : 1;
        }
        else
        {
            using var browser = new WebDesk(Environment.GetEnvironmentVariable("APP_URL"));
            browser.Login("anna");
            var times = new List<long>();
            Listing list = null;
            for (var i = 0; i < 5; i++)
            {
                var watch = Stopwatch.StartNew();
                list = browser.List();
                times.Add(watch.ElapsedMilliseconds);
            }
            var bytes = browser.LastBytes;
            var search = Stopwatch.StartNew();
            var found = browser.List("fulda");
            Console.WriteLine($"{Environment.GetEnvironmentVariable("APP_NAME") ?? "web"}: list page of {list.Rows.Count:#,##0} rows ({list.Count}), {bytes:#,##0} bytes, in {times.Order().ElementAt(2)} ms (median of 5); " +
                              $"search for 'fulda': {found.Count}, {browser.LastBytes:#,##0} bytes in {search.ElapsedMilliseconds} ms");
            return 0;
        }
    }
}
