using Xunit;

/// <summary>The files that are already on drive D: have to arrive in the bucket and look as they did.
/// Against the finished version the copy is its own "copy-from-disk" command; against the first port it is
/// "aws s3 sync", which is what one reaches for first.</summary>
[Trait("Kind", "Copy")]
public class CopyTests
{
    private static readonly (int Order, string Name, int Size, DateTime Written)[] Old =
    [
        (7, "Order.pdf", 5000, new DateTime(2019, 3, 4, 10, 11, 12, 345, DateTimeKind.Utc)),
        (7, "Lieferschein Müller #3.pdf", 7000, new DateTime(2021, 11, 30, 23, 59, 59, 900, DateTimeKind.Utc)),
        (7, "Scan.PDF", 9000, new DateTime(2023, 6, 15, 8, 0, 0, 0, DateTimeKind.Utc)),
        (8, "Order.pdf", 100, new DateTime(2024, 1, 2, 3, 4, 5, 678, DateTimeKind.Utc)),
    ];

    private static string OldDisk()
    {
        var root = Path.Combine(Path.GetTempPath(), "old-disk-" + Guid.NewGuid().ToString("N"));
        foreach (var (file, i) in Old.Select((f, i) => (f, i))) Write(root, file.Order, file.Name, file.Size, i, file.Written);
        return root;
    }

    private static void Write(string root, int order, string name, int size, int seed, DateTime written)
    {
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "orders", order.ToString())).FullName, name);
        File.WriteAllBytes(path, App.Bytes(size, seed));
        File.SetLastWriteTimeUtc(path, written);
    }

    private static string Copy(App app, string root)
    {
        var (exitCode, output) = App.Version == "after"
            ? app.Run("dotnet", App.Dll, "copy-from-disk", root)
            : app.Run("aws", "s3", "sync", Path.Combine(root, "orders"), $"s3://{App.Bucket}/{app.Prefix}orders", "--endpoint-url", App.S3Url, "--no-progress");
        Assert.True(exitCode == 0, output);
        return output.Trim();
    }

    [Fact(DisplayName = "C1 Copied files keep name, size, content and upload time")]
    public async Task Copy_keeps_everything()
    {
        await using var app = await App.Start();
        var root = OldDisk();
        Copy(app, root);

        var list = await app.List(7);
        Console.WriteLine("RECORD C1: " + string.Join("; ", list.Select(a => $"{a.Name} {a.UploadedAt:yyyy-MM-dd HH:mm:ss.fff}")));
        Assert.Equal(["Scan.PDF", "Lieferschein Müller #3.pdf", "Order.pdf"], list.Select(a => a.Name));
        Assert.Equal([9000L, 7000L, 5000L], list.Select(a => a.Size));
        Assert.Equal(Old.Where(f => f.Order == 7).Select(f => f.Written).OrderDescending(), list.Select(a => a.UploadedAt));
        foreach (var (file, i) in Old.Select((f, i) => (f, i)))
            Assert.Equal(App.Bytes(file.Size, i), await app.Http.GetByteArrayAsync(App.Url(file.Order, file.Name)));
        Assert.Equal("application/pdf", (await app.Http.GetAsync(App.Url(7, "Scan.PDF"))).Content.Headers.ContentType?.MediaType);
    }

    [Fact(DisplayName = "C2 The copy can run again: nothing is doubled, new files are picked up")]
    public async Task Copy_twice()
    {
        await using var app = await App.Start();
        var root = OldDisk();
        Copy(app, root);
        // The old application stays in use until the switch, so the copy runs once early and once at the end.
        Write(root, 7, "late.pdf", 300, 9, new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc));
        Console.WriteLine("RECORD C2: second run: " + Copy(app, root).Replace("\n", " | "));

        Assert.Equal(4, (await app.List(7)).Count);
        Assert.Single(await app.List(8));
        Assert.Equal(App.Bytes(5000, 0), await app.Http.GetByteArrayAsync(App.Url(7, "Order.pdf")));
    }

    [Fact(DisplayName = "C3 After the copy, a new upload does not replace an old file with the same name")]
    public async Task Upload_after_copy()
    {
        await using var app = await App.Start();
        Copy(app, OldDisk());

        // The old file is "Scan.PDF". The scanner sends "scan.pdf".
        var added = await app.Upload(7, "scan.pdf", App.Bytes(50, 99));
        Assert.Equal("scan (1).pdf", added.Name);
        Assert.Equal(App.Bytes(9000, 2), await app.Http.GetByteArrayAsync(App.Url(7, "Scan.PDF")));
        Assert.Equal(4, (await app.List(7)).Count);
    }
}
