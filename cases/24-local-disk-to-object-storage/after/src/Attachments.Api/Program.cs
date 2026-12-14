// Order attachments in object storage. The addresses and answers are those of the old application.
using System.Net;
using Amazon.S3;
using Microsoft.Net.Http.Headers;

var store = ObjectStore.FromEnvironment();

if (args is ["copy-from-disk", var root])
{
    var (copied, skipped) = await store.CopyFromDisk(root, CancellationToken.None);
    Console.WriteLine($"copied {copied}, skipped {skipped} (already in the bucket)");
    return 0;
}

if (Environment.GetEnvironmentVariable("ATTACHMENTS_SKIP_STORE_CHECK") != "1")
{
    try { await store.VerifyConditionalWrites(CancellationToken.None); }
    catch (InvalidOperationException e) { Console.Error.WriteLine("FATAL " + e.Message); return 1; }
}

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

app.MapPost("/orders/{orderId:int}/attachments", async (int orderId, IFormFile file, CancellationToken stop) =>
{
    var name = ObjectStore.FileName(file.FileName);
    if (name.Length == 0) return Results.BadRequest();
    await using var content = file.OpenReadStream();
    var added = await store.Add(orderId, name, content, stop);
    return Results.Created($"/orders/{orderId}/attachments/{Uri.EscapeDataString(added.Name)}", added);
}).DisableAntiforgery();

app.MapGet("/orders/{orderId:int}/attachments", async (int orderId, CancellationToken stop) =>
    Results.Ok(await store.List(orderId, stop)));

app.MapGet("/orders/{orderId:int}/attachments/{name}", async (int orderId, string name, HttpContext http, CancellationToken stop) =>
{
    // The object is never read into memory and never has to be seekable: a range request is passed on,
    // and the store answers with exactly those bytes.
    var range = http.Request.Headers.Range.ToString();
    var single = range.StartsWith("bytes=", StringComparison.Ordinal) && !range.Contains(',');
    try
    {
        using var stored = await store.Open(orderId, ObjectStore.FileName(name), single ? range : null, stop);
        var disposition = new ContentDispositionHeaderValue("attachment");
        disposition.SetHttpFileName(ObjectStore.NameOf(stored));

        http.Response.StatusCode = (int)stored.HttpStatusCode;                 // 200 or 206
        http.Response.ContentType = stored.Headers.ContentType;
        http.Response.ContentLength = stored.ContentLength;
        http.Response.Headers.AcceptRanges = "bytes";
        http.Response.Headers.ContentDisposition = disposition.ToString();
        if (stored.ContentRange is { Length: > 0 } contentRange) http.Response.Headers.ContentRange = contentRange;
        await stored.ResponseStream.CopyToAsync(http.Response.Body, stop);
    }
    catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
    {
        http.Response.StatusCode = 404;
    }
    catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
    {
        http.Response.StatusCode = 416;
    }
});

app.MapDelete("/orders/{orderId:int}/attachments/{name}", async (int orderId, string name, CancellationToken stop) =>
    await store.Remove(orderId, ObjectStore.FileName(name), stop) ? Results.NoContent() : Results.NotFound());

app.MapDelete("/orders/{orderId:int}/attachments", async (int orderId, CancellationToken stop) =>
{
    await store.RemoveAll(orderId, stop);
    return Results.NoContent();
});

app.Run();
return 0;
