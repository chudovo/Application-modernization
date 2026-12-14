using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.StaticFiles;

public record Attachment(string Name, long Size, DateTime UploadedAt);

/// <summary>Everything the application knows about object storage. One object per attachment:
/// key      orders/&lt;order id&gt;/&lt;file name in lower case&gt;
/// metadata name (as uploaded, percent-encoded), uploaded-at (ISO 8601 with fractions)</summary>
public class ObjectStore
{
    private static readonly FileExtensionContentTypeProvider ContentTypes = new();
    private readonly IAmazonS3 _s3;
    private readonly string _bucket, _prefix;

    public ObjectStore(IAmazonS3 s3, string bucket, string prefix) => (_s3, _bucket, _prefix) = (s3, bucket, prefix);

    public static ObjectStore FromEnvironment()
    {
        var config = new AmazonS3Config();
        if (Environment.GetEnvironmentVariable("ATTACHMENTS_S3_URL") is { Length: > 0 } url)
        {
            // An S3-compatible store that is not AWS: address the bucket in the path, and do not send the
            // checksum trailer that version 4 of the SDK adds by default (not every store accepts it).
            config.ServiceURL = url;
            config.ForcePathStyle = true;
            config.AuthenticationRegion = Environment.GetEnvironmentVariable("ATTACHMENTS_S3_REGION") ?? "us-east-1";
            config.RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED;
            config.ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED;
        }
        return new ObjectStore(new AmazonS3Client(config),
            Environment.GetEnvironmentVariable("ATTACHMENTS_S3_BUCKET") ?? "attachments",
            Environment.GetEnvironmentVariable("ATTACHMENTS_S3_PREFIX") ?? "");
    }

    /// <summary>The last segment of what the browser sent, whichever separator its operating system uses.
    /// Path.GetFileName only knows the separators of the system the server runs on.</summary>
    public static string FileName(string sent) => sent[(sent.LastIndexOfAny(['/', '\\']) + 1)..].Trim();

    public static string ContentType(string name) =>
        ContentTypes.TryGetContentType(name, out var type) ? type : "application/octet-stream";

    private string Folder(int orderId) => $"{_prefix}orders/{orderId}/";

    /// <summary>On the old server "Scan.PDF" and "scan.pdf" were one file, because NTFS said so.
    /// Keys are compared byte by byte, so the rule moves into the key.</summary>
    private string Key(int orderId, string name) => Folder(orderId) + name.ToLowerInvariant();

    /// <summary>Stores the content under the name, or under "name (1).ext", "name (2).ext" if that is taken.</summary>
    public async Task<Attachment> Add(int orderId, string name, Stream content, CancellationToken stop)
    {
        var uploadedAt = DateTime.UtcNow;
        for (var n = 0; ; n++)
        {
            var candidate = n == 0 ? name : $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}";
            content.Position = 0;
            if (await PutIfAbsent(Key(orderId, candidate), candidate, uploadedAt, content, stop))
                return new Attachment(candidate, content.Length, uploadedAt);
        }
    }

    /// <summary>Writes the object only if the key is free. The store decides that, in one request:
    /// "If-None-Match: *" is answered with 412 when the key exists. Asking first and writing afterwards
    /// are two requests, and another upload fits between them.</summary>
    public async Task<bool> PutIfAbsent(string key, string name, DateTime uploadedAt, Stream content, CancellationToken stop)
    {
        var request = new PutObjectRequest
        {
            BucketName = _bucket, Key = key, InputStream = content, AutoCloseStream = false,
            ContentType = ContentType(name), IfNoneMatch = "*",
        };
        request.Metadata["name"] = Uri.EscapeDataString(name);                 // metadata is ASCII only
        request.Metadata["uploaded-at"] = uploadedAt.ToUniversalTime().ToString("o");
        while (true)
        {
            try
            {
                await _s3.PutObjectAsync(request, stop);
                return true;
            }
            catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.PreconditionFailed)
            {
                return false;
            }
            catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.Conflict)
            {
                content.Position = 0;       // another write to the same key is in flight: ask again
            }
        }
    }

    public async Task<List<Attachment>> List(int orderId, CancellationToken stop)
    {
        var found = new System.Collections.Concurrent.ConcurrentBag<Attachment>();
        // The listing has key, size and the time the object was written, to the second. Name and upload time
        // are in the metadata, and the metadata is only returned for one object at a time.
        await Parallel.ForEachAsync(Keys(Folder(orderId), stop), new ParallelOptions { MaxDegreeOfParallelism = 16, CancellationToken = stop },
            async (listed, cancel) =>
            {
                try
                {
                    var head = await _s3.GetObjectMetadataAsync(_bucket, listed.Key, cancel);
                    found.Add(Describe(listed.Key, head.ContentLength, head.Metadata, head.LastModified));
                }
                catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound) { /* deleted in between */ }
            });
        return found.OrderByDescending(a => a.UploadedAt).ThenBy(a => a.Name, StringComparer.Ordinal).ToList();
    }

    public Task<GetObjectResponse> Open(int orderId, string name, string? range, CancellationToken stop)
    {
        var request = new GetObjectRequest { BucketName = _bucket, Key = Key(orderId, name) };
        if (range is not null) request.ByteRange = new ByteRange(range);
        return _s3.GetObjectAsync(request, stop);
    }

    public static string NameOf(GetObjectResponse stored) => Describe(stored.Key, 0, stored.Metadata, stored.LastModified).Name;

    /// <summary>Deleting a key that does not exist is a success for object storage. The old application
    /// answered 404, so it has to be asked first.</summary>
    public async Task<bool> Remove(int orderId, string name, CancellationToken stop)
    {
        try { await _s3.GetObjectMetadataAsync(_bucket, Key(orderId, name), stop); }
        catch (AmazonS3Exception e) when (e.StatusCode == HttpStatusCode.NotFound) { return false; }
        await _s3.DeleteObjectAsync(_bucket, Key(orderId, name), stop);
        return true;
    }

    public async Task RemoveAll(int orderId, CancellationToken stop)
    {
        // There is no folder to delete. The keys are listed page by page and deleted page by page.
        var page = new List<KeyVersion>();
        await foreach (var listed in Keys(Folder(orderId), stop))
        {
            page.Add(new KeyVersion { Key = listed.Key });
            if (page.Count == 1000) { await DeletePage(page, stop); page = []; }
        }
        if (page.Count > 0) await DeletePage(page, stop);
    }

    private async Task DeletePage(List<KeyVersion> keys, CancellationToken stop)
    {
        var result = await _s3.DeleteObjectsAsync(new DeleteObjectsRequest { BucketName = _bucket, Objects = keys }, stop);
        if (result.DeleteErrors is { Count: > 0 } errors)
            throw new IOException($"{errors.Count} objects could not be deleted, first: {errors[0].Key} {errors[0].Code}");
    }

    /// <summary>All keys under a prefix. One answer holds at most 1,000 keys and says whether there are more.</summary>
    private async IAsyncEnumerable<S3Object> Keys(string prefix, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken stop)
    {
        var request = new ListObjectsV2Request { BucketName = _bucket, Prefix = prefix };
        ListObjectsV2Response page;
        do
        {
            page = await _s3.ListObjectsV2Async(request, stop);
            foreach (var listed in page.S3Objects ?? []) yield return listed;
            request.ContinuationToken = page.NextContinuationToken;
        } while (page.IsTruncated == true);
    }

    private static Attachment Describe(string key, long size, MetadataCollection metadata, DateTime? lastModified)
    {
        // An object that was put into the bucket by something else has no metadata of ours.
        var name = metadata["name"] is { Length: > 0 } encoded ? Uri.UnescapeDataString(encoded) : key[(key.LastIndexOf('/') + 1)..];
        var uploadedAt = DateTime.TryParse(metadata["uploaded-at"], null, System.Globalization.DateTimeStyles.RoundtripKind, out var stored)
            ? stored : lastModified ?? default;
        return new Attachment(name, size, uploadedAt.ToUniversalTime());
    }

    /// <summary>The guarantee that two uploads never share a name now rests on the store honouring
    /// "If-None-Match: *". A store that does not know the header ignores it and overwrites. So it is tried
    /// once at start, and the application does not start on a store that fails it.</summary>
    public async Task VerifyConditionalWrites(CancellationToken stop)
    {
        var key = $"{_prefix}.store-check/{Guid.NewGuid():N}";
        try
        {
            var first = await PutIfAbsent(key, "check", DateTime.UtcNow, new MemoryStream([1]), stop);
            var second = await PutIfAbsent(key, "check", DateTime.UtcNow, new MemoryStream([2]), stop);
            if (!first || second)
                throw new InvalidOperationException(
                    "The object store accepted a second write to an existing key although the request said If-None-Match: *. " +
                    "Uploads with the same name would overwrite each other. Refusing to start.");
        }
        finally
        {
            await _s3.DeleteObjectAsync(_bucket, key, CancellationToken.None);
        }
    }

    /// <summary>One-time copy of the old folder tree (orders\&lt;id&gt;\&lt;file&gt;) into the bucket. The upload time of an
    /// object cannot be set, the store sets it to the moment of the copy; the time the old application showed
    /// (the last write time of the file) goes into the metadata. Safe to run again: existing keys are skipped.</summary>
    public async Task<(int Copied, int Skipped)> CopyFromDisk(string root, CancellationToken stop)
    {
        int copied = 0, skipped = 0;
        var orders = new DirectoryInfo(Path.Combine(root, "orders"));
        foreach (var folder in orders.Exists ? orders.GetDirectories() : [])
        {
            if (!int.TryParse(folder.Name, out var orderId)) continue;
            foreach (var file in folder.GetFiles())
            {
                await using var content = file.OpenRead();
                if (await PutIfAbsent(Key(orderId, file.Name), file.Name, file.LastWriteTimeUtc, content, stop)) copied++;
                else skipped++;
            }
        }
        return (copied, skipped);
    }
}
