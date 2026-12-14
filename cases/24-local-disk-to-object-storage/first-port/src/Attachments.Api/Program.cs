// The first port: every file call replaced by the object storage call that looks like it.
// File.Exists -> HEAD, FileStream -> PutObject, GetFiles -> ListObjectsV2, File.Delete -> DeleteObject.
// It builds, every endpoint answers, and a file uploaded by hand can be downloaded again.
using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

var bucket = Environment.GetEnvironmentVariable("ATTACHMENTS_S3_BUCKET") ?? "attachments";
var prefix = Environment.GetEnvironmentVariable("ATTACHMENTS_S3_PREFIX") ?? "";
var config = new AmazonS3Config();
if (Environment.GetEnvironmentVariable("ATTACHMENTS_S3_URL") is { Length: > 0 } url)
{
    config.ServiceURL = url;
    config.ForcePathStyle = true;
    config.AuthenticationRegion = Environment.GetEnvironmentVariable("ATTACHMENTS_S3_REGION") ?? "us-east-1";
    config.RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED;
    config.ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED;
}
var s3 = new AmazonS3Client(config);

string Folder(int orderId) => $"{prefix}orders/{orderId}/";

async Task<bool> Exists(string key)
{
    try { await s3.GetObjectMetadataAsync(bucket, key); return true; }
    catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound) { return false; }
}

app.MapPost("/orders/{orderId:int}/attachments", async (int orderId, IFormFile file) =>
{
    var name = Path.GetFileName(file.FileName);
    if (string.IsNullOrWhiteSpace(name)) return Results.BadRequest();

    var candidate = name;
    for (var n = 1; await Exists(Folder(orderId) + candidate); n++)
        candidate = $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";

    await using var content = file.OpenReadStream();
    await s3.PutObjectAsync(new PutObjectRequest
    {
        BucketName = bucket, Key = Folder(orderId) + candidate, InputStream = content, ContentType = file.ContentType,
    });
    var stored = await s3.GetObjectMetadataAsync(bucket, Folder(orderId) + candidate);
    return Results.Created($"/orders/{orderId}/attachments/{Uri.EscapeDataString(candidate)}",
        new Attachment(candidate, stored.ContentLength, stored.LastModified!.Value.ToUniversalTime()));
}).DisableAntiforgery();

app.MapGet("/orders/{orderId:int}/attachments", async (int orderId) =>
{
    var listing = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = Folder(orderId) });
    return Results.Ok((listing.S3Objects ?? [])
        .OrderByDescending(o => o.LastModified)              // newest first
        .Select(o => new Attachment(o.Key[Folder(orderId).Length..], o.Size ?? 0, o.LastModified!.Value.ToUniversalTime())));
});

app.MapGet("/orders/{orderId:int}/attachments/{name}", async (int orderId, string name) =>
{
    try
    {
        var stored = await s3.GetObjectAsync(bucket, Folder(orderId) + Path.GetFileName(name));
        return Results.File(stored.ResponseStream, stored.Headers.ContentType, Path.GetFileName(name), enableRangeProcessing: true);
    }
    catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound)
    {
        return Results.NotFound();
    }
});

app.MapDelete("/orders/{orderId:int}/attachments/{name}", async (int orderId, string name) =>
{
    await s3.DeleteObjectAsync(bucket, Folder(orderId) + Path.GetFileName(name));
    return Results.NoContent();
});

app.MapDelete("/orders/{orderId:int}/attachments", async (int orderId) =>
{
    var listing = await s3.ListObjectsV2Async(new ListObjectsV2Request { BucketName = bucket, Prefix = Folder(orderId) });
    if (listing.S3Objects is { Count: > 0 } objects)
        await s3.DeleteObjectsAsync(new DeleteObjectsRequest
        {
            BucketName = bucket, Objects = objects.Select(o => new KeyVersion { Key = o.Key }).ToList(),
        });
    return Results.NoContent();
});

app.Run();

record Attachment(string Name, long Size, DateTime UploadedAt);
