using System.Text.Encodings.Web;
using System.Text.Json;

namespace Billing;

/// <summary>One JSON object per line on standard output. The platform collects it; there is no log file.</summary>
public static class Log
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static void Write(string level, string message, params (string Name, object Value)[] fields)
    {
        var entry = new Dictionary<string, object>
        {
            ["time"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ"),
            ["level"] = level,
            ["message"] = message,
        };
        foreach (var (name, value) in fields) entry[name] = value;
        Console.Out.WriteLine(JsonSerializer.Serialize(entry, Json));
        Console.Out.Flush();
    }
}
