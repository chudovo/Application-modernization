// Order attachments, kept as files on drive D: of the one server this application runs on.
// D:\Attachments\orders\<order id>\<file name>
using Microsoft.AspNetCore.StaticFiles;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var root = Environment.GetEnvironmentVariable("ATTACHMENTS_ROOT") ?? @"D:\Attachments";
var contentTypes = new FileExtensionContentTypeProvider();

string Folder(int orderId) => Path.Combine(root, "orders", orderId.ToString());
string ContentType(string name) => contentTypes.TryGetContentType(name, out var type) ? type : "application/octet-stream";

app.MapPost("/orders/{orderId:int}/attachments", async (int orderId, IFormFile file) =>
{
    // Old browsers send the full path of the file on the user's machine.
    var name = Path.GetFileName(file.FileName);
    if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest();

    var folder = Folder(orderId);
    Directory.CreateDirectory(folder);

    // A second "scan.pdf" becomes "scan (1).pdf". CreateNew fails if the file exists, and the file system
    // decides that for all requests at once.
    for (var n = 0; ; n++)
    {
        var candidate = n == 0 ? name : $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
        var path = Path.Combine(folder, candidate);
        try
        {
            await using (var target = new FileStream(path, FileMode.CreateNew))
                await file.CopyToAsync(target);
        }
        catch (IOException) when (File.Exists(path) && n < 1000)
        {
            continue;
        }
        var info = new FileInfo(path);
        return Results.Created($"/orders/{orderId}/attachments/{Uri.EscapeDataString(candidate)}",
            new Attachment(candidate, info.Length, info.LastWriteTimeUtc));
    }
}).DisableAntiforgery();

app.MapGet("/orders/{orderId:int}/attachments", (int orderId) =>
{
    var folder = new DirectoryInfo(Folder(orderId));
    if (!folder.Exists) return Results.Ok(Array.Empty<Attachment>());
    return Results.Ok(folder.GetFiles()
        .OrderByDescending(f => f.LastWriteTimeUtc)          // newest first
        .Select(f => new Attachment(f.Name, f.Length, f.LastWriteTimeUtc)));
});

app.MapGet("/orders/{orderId:int}/attachments/{name}", (int orderId, string name) =>
{
    var path = Path.Combine(Folder(orderId), Path.GetFileName(name));
    if (!File.Exists(path)) return Results.NotFound();
    return Results.File(path, ContentType(name), Path.GetFileName(path), enableRangeProcessing: true);
});

app.MapDelete("/orders/{orderId:int}/attachments/{name}", (int orderId, string name) =>
{
    var path = Path.Combine(Folder(orderId), Path.GetFileName(name));
    if (!File.Exists(path)) return Results.NotFound();
    File.Delete(path);
    return Results.NoContent();
});

app.MapDelete("/orders/{orderId:int}/attachments", (int orderId) =>
{
    if (Directory.Exists(Folder(orderId))) Directory.Delete(Folder(orderId), recursive: true);
    return Results.NoContent();
});

app.Run();

record Attachment(string Name, long Size, DateTime UploadedAt);
