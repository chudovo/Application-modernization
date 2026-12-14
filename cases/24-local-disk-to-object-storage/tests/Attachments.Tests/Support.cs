using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

public record Attachment(string Name, long Size, DateTime UploadedAt);

/// <summary>Starts the application under test the way it runs in production: as its own process, once or
/// several times, and talks to it over HTTP only. Which application is chosen by ATTACHMENTS_APP
/// (before, first-port, after), how many copies by ATTACHMENTS_INSTANCES.</summary>
public sealed class App : IAsyncDisposable
{
    public static readonly string Version = Environment.GetEnvironmentVariable("ATTACHMENTS_APP") ?? "after";
    public static readonly int Instances = int.Parse(Environment.GetEnvironmentVariable("ATTACHMENTS_INSTANCES") ?? "1");
    public static readonly string S3Url = Environment.GetEnvironmentVariable("ATTACHMENTS_S3_URL") ?? "http://localhost:8333";
    public static readonly string Bucket = Environment.GetEnvironmentVariable("ATTACHMENTS_S3_BUCKET") ?? "attachments";
    public static bool OnDisk => Version == "before";

    private readonly List<Process> _processes = [];
    private readonly List<string> _folders = [];
    private readonly List<Uri> _addresses = [];
    private int _next;

    public HttpClient Http { get; }
    public string Prefix { get; } = $"test-{Guid.NewGuid():N}/";

    private App() => Http = new HttpClient(new RoundRobin(this)) { BaseAddress = new Uri("http://app/"), Timeout = TimeSpan.FromMinutes(2) };

    public static string CaseRoot
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (!File.Exists(Path.Combine(folder!.FullName, "global.json"))) folder = folder.Parent;
            return folder.FullName;
        }
    }

    public static string Dll => Path.Combine(CaseRoot, Version, "src", "Attachments.Api", "bin", "Release", "net10.0", "Attachments.Api.dll");

    public Dictionary<string, string> Environment_ => new()
    {
        ["ATTACHMENTS_S3_URL"] = S3Url, ["ATTACHMENTS_S3_BUCKET"] = Bucket, ["ATTACHMENTS_S3_PREFIX"] = Prefix,
        ["AWS_ACCESS_KEY_ID"] = Environment.GetEnvironmentVariable("AWS_ACCESS_KEY_ID") ?? "test",
        ["AWS_SECRET_ACCESS_KEY"] = Environment.GetEnvironmentVariable("AWS_SECRET_ACCESS_KEY") ?? "test-secret",
        ["AWS_EC2_METADATA_DISABLED"] = "true",
    };

    public static async Task<App> Start()
    {
        var app = new App();
        for (var i = 0; i < Instances; i++)
        {
            var port = FreePort();
            var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
            start.ArgumentList.Add(Dll);
            start.Environment["ASPNETCORE_URLS"] = $"http://127.0.0.1:{port}";
            start.Environment["Logging__LogLevel__Default"] = "Warning";
            if (OnDisk)
            {
                // Every instance has a disk of its own, as every server and every container does.
                var folder = Path.Combine(Path.GetTempPath(), "attachments-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(folder);
                app._folders.Add(folder);
                start.Environment["ATTACHMENTS_ROOT"] = folder;
            }
            else
            {
                foreach (var (name, value) in app.Environment_) start.Environment[name] = value;
            }
            var process = Process.Start(start)!;
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) Console.WriteLine("APP " + e.Data); };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            app._processes.Add(process);
            app._addresses.Add(new Uri($"http://127.0.0.1:{port}/"));
        }

        using var probe = new HttpClient();
        foreach (var (address, process) in app._addresses.Zip(app._processes))
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                if (process.HasExited) throw new InvalidOperationException($"The application ended at start with exit code {process.ExitCode}.");
                try { if ((await probe.GetAsync(new Uri(address, "orders/0/attachments"))).IsSuccessStatusCode) break; }
                catch (HttpRequestException) when (DateTime.UtcNow < deadline) { }
                await Task.Delay(50);
            }
        }
        return app;
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>The load balancer: every request goes to the next instance.</summary>
    private sealed class RoundRobin(App app) : DelegatingHandler(new SocketsHttpHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken stop)
        {
            var address = app._addresses[Interlocked.Increment(ref app._next) % app._addresses.Count];
            request.RequestUri = new Uri(address, request.RequestUri!.PathAndQuery);
            return base.SendAsync(request, stop);
        }
    }

    // ---- what a client does ----

    public static string Url(int order, string? name = null) =>
        $"orders/{order}/attachments" + (name is null ? "" : "/" + Uri.EscapeDataString(name));

    /// <summary>A form upload as a browser sends it: the file name as it is, in UTF-8, inside the quotes.</summary>
    public Task<HttpResponseMessage> Post(int order, string fileName, byte[] content, string contentType = "application/octet-stream")
    {
        var part = new ByteArrayContent(content);
        part.Headers.TryAddWithoutValidation("Content-Disposition", $"form-data; name=\"file\"; filename=\"{fileName}\"");
        part.Headers.TryAddWithoutValidation("Content-Type", contentType);
        var form = new MultipartFormDataContent { HeaderEncodingSelector = (_, _) => Encoding.UTF8 };
        form.Add(part);
        return Http.PostAsync(Url(order), form);
    }

    public async Task<Attachment> Upload(int order, string fileName, byte[] content, string contentType = "application/octet-stream")
    {
        var response = await Post(order, fileName, content, contentType);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Attachment>())!;
    }

    public async Task<List<Attachment>> List(int order) => (await Http.GetFromJsonAsync<List<Attachment>>(Url(order)))!;

    public static byte[] Bytes(int length, int seed = 1)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    /// <summary>Runs a command with the environment of the application (the copy tools).</summary>
    public (int ExitCode, string Output) Run(string file, params string[] arguments)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        foreach (var (name, value) in Environment_) start.Environment[name] = value;
        start.Environment["AWS_REQUEST_CHECKSUM_CALCULATION"] = "when_required";
        start.Environment["AWS_DEFAULT_REGION"] = "us-east-1";
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output + error.Result);
    }

    public async ValueTask DisposeAsync()
    {
        Http.Dispose();
        foreach (var process in _processes)
        {
            try { process.Kill(); await process.WaitForExitAsync(); } catch (InvalidOperationException) { }
            process.Dispose();
        }
        foreach (var folder in _folders)
            try { Directory.Delete(folder, true); } catch (IOException) { }
    }
}
