using System.Net;
using System.Net.Http.Headers;
using Xunit;

/// <summary>What the attachments of an order do, as a client sees it. Written against the old application on
/// its Windows server; every later version has to pass the same file.</summary>
[Trait("Kind", "Scenario")]
public class Scenarios
{
    [Fact(DisplayName = "01 An uploaded file comes back byte for byte, with its name")]
    public async Task Round_trip()
    {
        await using var app = await App.Start();
        var content = App.Bytes(300_000);

        var added = await app.Upload(7, "delivery-note.pdf", content, "application/pdf");
        Assert.Equal("delivery-note.pdf", added.Name);
        Assert.Equal(300_000, added.Size);

        var response = await app.Http.GetAsync(App.Url(7, "delivery-note.pdf"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(content, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("delivery-note.pdf", response.Content.Headers.ContentDisposition?.FileName?.Trim('"'));

        Assert.Equal(HttpStatusCode.NotFound, (await app.Http.GetAsync(App.Url(7, "no-such-file.pdf"))).StatusCode);
    }

    [Fact(DisplayName = "02 The content type follows the file extension, whatever the client claimed")]
    public async Task Content_type_from_extension()
    {
        await using var app = await App.Start();
        // Desktop clients and scanners send everything as application/octet-stream.
        await app.Upload(7, "scan.pdf", App.Bytes(1000), "application/octet-stream");
        await app.Upload(7, "photo.jpg", App.Bytes(1000), "application/octet-stream");

        Assert.Equal("application/pdf", (await app.Http.GetAsync(App.Url(7, "scan.pdf"))).Content.Headers.ContentType?.MediaType);
        Assert.Equal("image/jpeg", (await app.Http.GetAsync(App.Url(7, "photo.jpg"))).Content.Headers.ContentType?.MediaType);
    }

    [Fact(DisplayName = "03 The list shows name, size and upload time, newest first")]
    public async Task List_newest_first()
    {
        await using var app = await App.Start();
        var before = DateTime.UtcNow.AddSeconds(-2);
        await app.Upload(7, "a-order.pdf", App.Bytes(100));
        await Task.Delay(100);
        await app.Upload(7, "b-delivery-note.pdf", App.Bytes(200));
        await Task.Delay(100);
        await app.Upload(7, "c-invoice.pdf", App.Bytes(300));

        var list = await app.List(7);
        Assert.Equal(["c-invoice.pdf", "b-delivery-note.pdf", "a-order.pdf"], list.Select(a => a.Name));
        Assert.Equal([300L, 200L, 100L], list.Select(a => a.Size));
        Assert.All(list, a => Assert.InRange(a.UploadedAt, before, DateTime.UtcNow.AddSeconds(2)));
        Assert.True(list[0].UploadedAt > list[1].UploadedAt && list[1].UploadedAt > list[2].UploadedAt, "three uploads, three different times");
    }

    [Fact(DisplayName = "04 Names with umlauts, spaces, plus, hash and percent survive")]
    public async Task Special_names()
    {
        await using var app = await App.Start();
        string[] names = ["Lieferschein Müller + Söhne #12.pdf", "Rabatt 10% (März).txt", "Straße & Hausnummer.pdf", "übergröße.PDF"];
        foreach (var (name, i) in names.Select((n, i) => (n, i)))
            Assert.Equal(name, (await app.Upload(7, name, App.Bytes(500, i))).Name);

        Assert.Equal(names.Order(StringComparer.Ordinal), (await app.List(7)).Select(a => a.Name).Order(StringComparer.Ordinal));
        foreach (var (name, i) in names.Select((n, i) => (n, i)))
        {
            var response = await app.Http.GetAsync(App.Url(7, name));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(App.Bytes(500, i), await response.Content.ReadAsByteArrayAsync());
            Assert.Equal(name, response.Content.Headers.ContentDisposition?.FileNameStar);
        }
    }

    [Fact(DisplayName = "05 A second file with the same name is kept next to the first")]
    public async Task Same_name_twice()
    {
        await using var app = await App.Start();
        Assert.Equal("scan.pdf", (await app.Upload(7, "scan.pdf", App.Bytes(100, 1))).Name);
        Assert.Equal("scan (1).pdf", (await app.Upload(7, "scan.pdf", App.Bytes(100, 2))).Name);
        Assert.Equal("scan (2).pdf", (await app.Upload(7, "scan.pdf", App.Bytes(100, 3))).Name);

        Assert.Equal(App.Bytes(100, 1), await app.Http.GetByteArrayAsync(App.Url(7, "scan.pdf")));
        Assert.Equal(App.Bytes(100, 2), await app.Http.GetByteArrayAsync(App.Url(7, "scan (1).pdf")));
        Assert.Equal(App.Bytes(100, 3), await app.Http.GetByteArrayAsync(App.Url(7, "scan (2).pdf")));
    }

    [Fact(DisplayName = "06 Ten uploads of the same name at the same moment are all kept")]
    public async Task Same_name_at_once()
    {
        await using var app = await App.Start();
        // Ten people at a goods-in desk, each scanning a page into the same order. Every scanner calls it "scan.pdf".
        var added = await Task.WhenAll(Enumerable.Range(0, 10).Select(i => app.Upload(7, "scan.pdf", App.Bytes(1000, i))));

        var list = await app.List(7);
        Console.WriteLine($"RECORD 06: ten uploads answered 201, {list.Count} files in the list, {added.Select(a => a.Name).Distinct().Count()} different names given out");
        Assert.Equal(10, list.Count);
        Assert.Equal(10, added.Select(a => a.Name).Distinct().Count());
        foreach (var (attachment, i) in added.Select((a, i) => (a, i)))
            Assert.Equal(App.Bytes(1000, i), await app.Http.GetByteArrayAsync(App.Url(7, attachment.Name)));
    }

    [Fact(DisplayName = "07 A range request is answered with 206 and exactly those bytes")]
    public async Task Range()
    {
        await using var app = await App.Start();
        var content = App.Bytes(100_000);
        await app.Upload(7, "manual.pdf", content);

        // A PDF viewer that opens page 40 first, and a download that is resumed.
        foreach (var (from, to, expected) in new (long?, long?, byte[])[]
                 {
                     (1000, 1999, content[1000..2000]), (90_000, null, content[90_000..]), (null, 500, content[^500..]),
                 })
        {
            var request = new HttpRequestMessage(HttpMethod.Get, App.Url(7, "manual.pdf")) { Headers = { Range = new RangeHeaderValue(from, to) } };
            var response = await app.Http.SendAsync(request);
            Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
            Assert.Equal(expected, await response.Content.ReadAsByteArrayAsync());
            Assert.Equal(100_000, response.Content.Headers.ContentRange?.Length);
        }
        Assert.Contains("bytes", (await app.Http.GetAsync(App.Url(7, "manual.pdf"))).Headers.AcceptRanges);
    }

    [Fact(DisplayName = "08 Names that differ only in upper and lower case are the same file")]
    public async Task Case_of_names()
    {
        await using var app = await App.Start();
        await app.Upload(7, "Scan.pdf", App.Bytes(100, 1));

        // A link typed by hand or stored by another system in lower case.
        var response = await app.Http.GetAsync(App.Url(7, "scan.PDF"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(App.Bytes(100, 1), await response.Content.ReadAsByteArrayAsync());

        // The same name in another spelling is the same name, so it gets a number.
        Assert.Equal("SCAN (1).PDF", (await app.Upload(7, "SCAN.PDF", App.Bytes(100, 2))).Name);
        Assert.Equal(["SCAN (1).PDF", "Scan.pdf"], (await app.List(7)).Select(a => a.Name).Order(StringComparer.Ordinal));

        Assert.Equal(HttpStatusCode.NoContent, (await app.Http.DeleteAsync(App.Url(7, "SCAN.pdf"))).StatusCode);
        Assert.Equal(["SCAN (1).PDF"], (await app.List(7)).Select(a => a.Name));
    }

    [Fact(DisplayName = "09 A name sent with a Windows path is stored under its last part")]
    public async Task Windows_path_in_name()
    {
        await using var app = await App.Start();
        // Internet Explorer and some desktop clients send the full path of the file on the user's machine.
        var added = await app.Upload(7, @"C:\Users\meier\Desktop\scan.pdf", App.Bytes(100));

        Assert.Equal("scan.pdf", added.Name);
        Assert.Equal(["scan.pdf"], (await app.List(7)).Select(a => a.Name));
        Assert.Equal(HttpStatusCode.OK, (await app.Http.GetAsync(App.Url(7, "scan.pdf"))).StatusCode);
    }

    [Fact(DisplayName = "10 A deleted file is gone, and deleting what is not there is a 404")]
    public async Task Delete()
    {
        await using var app = await App.Start();
        await app.Upload(7, "keep.pdf", App.Bytes(100));
        await app.Upload(7, "remove.pdf", App.Bytes(100));

        Assert.Equal(HttpStatusCode.NoContent, (await app.Http.DeleteAsync(App.Url(7, "remove.pdf"))).StatusCode);
        Assert.Equal(["keep.pdf"], (await app.List(7)).Select(a => a.Name));
        Assert.Equal(HttpStatusCode.NotFound, (await app.Http.GetAsync(App.Url(7, "remove.pdf"))).StatusCode);

        // The screen shows "already removed by someone else" on this answer.
        Assert.Equal(HttpStatusCode.NotFound, (await app.Http.DeleteAsync(App.Url(7, "remove.pdf"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Http.DeleteAsync(App.Url(7, "never-there.pdf"))).StatusCode);
    }

    [Fact(DisplayName = "11 An order with 1,100 files lists all of them")]
    public async Task Long_list()
    {
        await using var app = await App.Start();
        await UploadMany(app, 7, 1100);

        var list = await app.List(7);
        Console.WriteLine($"RECORD 11: 1,100 files uploaded, {list.Count} in the list");
        Assert.Equal(1100, list.Count);
        Assert.Equal(1100, list.Select(a => a.Name).Distinct().Count());
    }

    [Fact(DisplayName = "12 Removing all files of an order removes all of them")]
    public async Task Delete_all()
    {
        await using var app = await App.Start();
        await UploadMany(app, 7, 1100);
        await app.Upload(8, "other-order.pdf", App.Bytes(10));

        Assert.Equal(HttpStatusCode.NoContent, (await app.Http.DeleteAsync(App.Url(7))).StatusCode);

        var left = (await app.List(7)).Count;
        Console.WriteLine($"RECORD 12: 1,100 files, all removed with one request, {left} left");
        Assert.Equal(0, left);
        Assert.Single(await app.List(8));
    }

    [Fact(DisplayName = "13 Orders do not see each other's files")]
    public async Task Orders_are_separate()
    {
        await using var app = await App.Start();
        await app.Upload(7, "contract.pdf", App.Bytes(100, 1));
        await app.Upload(8, "contract.pdf", App.Bytes(100, 2));
        // A name that tries to leave the folder of its order ends up inside it.
        Assert.Equal("contract.pdf", (await app.Upload(7, "../8/contract.pdf", App.Bytes(100, 3))).Name[..8] + ".pdf");

        Assert.Empty(await app.List(9));
        Assert.Equal(2, (await app.List(7)).Count);
        Assert.Equal(App.Bytes(100, 2), await app.Http.GetByteArrayAsync(App.Url(8, "contract.pdf")));
        Assert.Single(await app.List(8));
    }

    private static async Task UploadMany(App app, int order, int count) =>
        await Parallel.ForEachAsync(Enumerable.Range(0, count), new ParallelOptions { MaxDegreeOfParallelism = 16 },
            async (i, _) => await app.Upload(order, $"page-{i:0000}.txt", App.Bytes(20, i)));
}
