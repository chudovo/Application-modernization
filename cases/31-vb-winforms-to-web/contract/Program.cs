using System.Diagnostics;
using System.Globalization;

// contract winforms|web [--expect-failures K1,K2,...]   the 30 checks against one version
// side-by-side                                          the desktop application and the web application on one database
// arithmetic                                            10,000 random quotes through the three sets of rounding rules
// volume                                                the list with 20,000 quotes
Func<IDesk> web = () => new WebDesk(Environment.GetEnvironmentVariable("APP_URL") ?? "http://localhost:5080");
Func<IDesk> desktop = () => new WinFormsDesk();

switch (args.FirstOrDefault())
{
    case "contract": return Contract();
    case "side-by-side": return SideBySide.Run(desktop, web);
    case "arithmetic": return Arithmetic.Run();
    case "volume": return Volume.Run(args[1]);
    case "seed": Seed.Reset(args.Length > 1 ? int.Parse(args[1]) : 0); return 0;
    default:
        Console.Error.WriteLine("usage: contract winforms|web [--expect-failures ids] | side-by-side | arithmetic | volume winforms|web | seed");
        return 2;
}

int Contract()
{
    var target = args[1];
    var expected = args.Length > 3 && args[2] == "--expect-failures" ? args[3].Split(',').ToHashSet() : [];
    var checks = new Checks(target == "winforms" ? desktop : web);
    var failed = new List<string>();
    var total = 0;
    var watch = Stopwatch.StartNew();
    foreach (var (id, title, run) in checks.All())
    {
        total++;
        Seed.Reset();
        string problem = null;
        try { run(); }
        catch (Exception e) { problem = (e is CheckFailed ? "" : e.GetType().Name + ": ") + e.Message; }
        finally { try { checks.CloseDesks(); } catch (Exception e) { problem ??= "closing: " + e.Message; } }
        if (problem != null) failed.Add(id);
        Console.WriteLine($"{(problem == null ? "PASS" : "FAIL")}  {id}  {title}{(problem == null ? "" : "\n          " + problem)}");
    }
    Console.WriteLine($"\n{target}: {total - failed.Count} of {total} checks passed in {watch.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)} s");
    if (expected.Count > 0)
    {
        var same = expected.SetEquals(failed);
        Console.WriteLine(same
            ? $"The {failed.Count} failures are the ones the README lists: {string.Join(", ", failed)}"
            : $"Expected failures {string.Join(",", expected.Order())}, got {string.Join(",", failed)}");
        return same ? 0 : 1;
    }
    return failed.Count == 0 ? 0 : 1;
}
