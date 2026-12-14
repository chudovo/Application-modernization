# Case 24: Files on a local disk to object storage

An application that keeps the attachments of orders as files on drive D: of its one Windows server, and the same
application keeping them in S3-compatible object storage, so that it can run in any number of copies on machines
whose disks do not last.

Thirteen scenarios drive the application over HTTP: upload, list, download, delete. They were written against the
old application on Windows and every later version has to pass the same file.

| | Before | After |
|---|---|---|
| Where the files are | `D:\Attachments\orders\<id>\<name>` | one object per file, key `orders/<id>/<name in lower case>` |
| Instances | one | any number |
| Two uploads with the same name | `FileMode.CreateNew`, the file system decides | `If-None-Match: *`, the store decides |
| `Scan.PDF` and `scan.pdf` | one file, because NTFS says so | one key, because the application lower-cases it |
| Name and upload time | the directory entry | object metadata (`name`, `uploaded-at`) |
| Range requests | served from the file | passed on to the store |
| A list of 1,100 files | one directory read | two pages of keys, then one request per object |
| Old files | already there | copied once, with their original times |
| Scenarios passing | 13 of 13 | 13 of 13, after 5 of 13 in the first port |

## Layout

```
before/src/Attachments.Api/      the old application, files on disk
first-port/src/Attachments.Api/  every file call replaced by the object storage call that looks like it
after/src/Attachments.Api/       the finished version; also the one-time copy (copy-from-disk)
tests/Attachments.Tests/         13 scenarios and 3 copy tests, the same file for all three versions
scripts/                         the two object stores used for testing, and the check for expected failures
```

All three are ASP.NET Core applications on .NET 10. The old one is an application that has already been moved to
.NET and still runs on its Windows server; what is left of the server in it is the disk.

## Run it

You need the .NET 10 SDK and Docker.

```bash
scripts/seaweedfs.sh                                  # an S3-compatible store on localhost:8333
dotnet build after/src/Attachments.Api -c Release
dotnet test tests/Attachments.Tests                   # 16 tests against the finished version
```

The tests start the application as its own process and talk to it over HTTP. Other versions and topologies:

```bash
dotnet build before/src/Attachments.Api -c Release
ATTACHMENTS_APP=before dotnet test tests/Attachments.Tests --filter Kind=Scenario
ATTACHMENTS_APP=before ATTACHMENTS_INSTANCES=2 dotnet test tests/Attachments.Tests --filter Kind=Scenario

dotnet build first-port/src/Attachments.Api -c Release
ATTACHMENTS_APP=first-port dotnet test tests/Attachments.Tests      # the copy tests need the AWS CLI
```

Another store: `ATTACHMENTS_S3_URL`, `ATTACHMENTS_S3_BUCKET`, `AWS_ACCESS_KEY_ID`, `AWS_SECRET_ACCESS_KEY`. Every test
uses its own key prefix.

## What is verified, and what is not

All results are from the GitHub Actions run named at the end of this file.

| Check | Where | Result |
|---|---|---|
| 13 scenarios, old application, files on NTFS | windows-latest | 13 / 13 |
| 13 scenarios, old application unchanged on Linux | ubuntu-latest, ext4 | 11 / 13 |
| 13 scenarios, old application, two instances with a disk each | ubuntu-latest | 1 / 13 |
| 13 scenarios, first port | SeaweedFS 4.57 | 5 / 13 |
| 3 copy tests, first port, files copied with `aws s3 sync` | SeaweedFS 4.57 | 1 / 3 |
| 13 scenarios and 3 copy tests, finished version | SeaweedFS 4.57 | 16 / 16 |
| 13 scenarios, finished version, two instances | SeaweedFS 4.57 | 13 / 13 |
| Finished version started on a store without conditional writes | Garage 2.1.0 | does not start, exit code 1 |

Not verified:

- **No cloud provider.** Nothing ran against Amazon S3, Azure Blob Storage or Google Cloud Storage. SeaweedFS and
  Garage are open-source stores that speak the S3 protocol, each on one machine in a container. Conditional writes
  (`If-None-Match: *` on `PutObject`) are documented for Amazon S3; this example has only seen them work on
  SeaweedFS. Azure and Google have the same idea under other names and need another client.
- **No large files.** The largest object is 300 KB. Multipart uploads, their left-over parts and the request body
  limit of the web server are not covered.
- **The store being away or slow.** A file system call does not time out. Every call here is a network request, and
  no test takes the store away.
- **Cost and speed.** The list of an order makes one request per object for its metadata. That is fine for a handful
  of attachments and wrong for thousands; then the index of names and times belongs into the database the
  application already has. This example has no database, so it stops here.
- **Access rights, encryption, lifecycle rules, versioning.** The bucket is private and the application is its only
  reader. Signed links that let a browser download directly from the store are not used.
- **Lower case.** `ToLowerInvariant` is not the table NTFS uses to compare names. For the Latin letters and umlauts
  in the tests the two agree; no test goes further.

## Step 1: the scenarios, against the old application

[`tests/Attachments.Tests/Scenarios.cs`](tests/Attachments.Tests/Scenarios.cs). On its Windows server the old
application passes all thirteen. Two of them describe behaviour that is nowhere in its code:

```csharp
[Fact(DisplayName = "08 Names that differ only in upper and lower case are the same file")]
public async Task Case_of_names()
{
    await using var app = await App.Start();
    await app.Upload(7, "Scan.pdf", App.Bytes(100, 1));

    // A link typed by hand or stored by another system in lower case.
    var response = await app.Http.GetAsync(App.Url(7, "scan.PDF"));
    Assert.Equal(HttpStatusCode.OK, response.StatusCode);

    // The same name in another spelling is the same name, so it gets a number.
    Assert.Equal("SCAN (1).PDF", (await app.Upload(7, "SCAN.PDF", App.Bytes(100, 2))).Name);
```

The same binaries on Linux, with the files on the disk of the container, pass 11 of 13. Scenario 08 fails because
ext4 compares names byte by byte. Scenario 09 fails because `Path.GetFileName` only knows the separators of the
system it runs on: a name sent as `C:\Users\meier\Desktop\scan.pdf` was stored as `scan.pdf` on Windows and is
stored under the whole string on Linux. Both happen before object storage is involved at all.

Started twice behind a load balancer, each instance with its own disk, the old application passes 1 of 13, and that
one by the luck of the rotation. This is the reason for the whole exercise: 1,100 uploads, 550 in the list.

## Step 2: the first port

[`first-port/src/Attachments.Api/Program.cs`](first-port/src/Attachments.Api/Program.cs) replaces each file call by
the call that looks like it: `File.Exists` becomes a HEAD request, `FileStream` becomes `PutObject`, `GetFiles`
becomes `ListObjectsV2`, `File.Delete` becomes `DeleteObject`. It builds without a warning, and a file uploaded by
hand can be downloaded again. It passes 5 of 13.

| Scenario | First port on SeaweedFS |
|---|---|
| 03 The list is newest first | the listing has the time to the second; three uploads within a second come back in key order |
| 06 Ten uploads of the same name at once | ten answers `201 Created`, one or two files in the list, depending on the run |
| 07 Range request | `200` with the whole file; the response stream of the store cannot seek |
| 08 Upper and lower case | `404`; keys are compared byte by byte |
| 09 Windows path in the name | stored under the whole string |
| 10 Deleting what is not there | `204`; deleting a missing key is a success |
| 11 1,100 files in the list | 1,000 in the list |
| 12 Remove all files of an order | 100 left |

Seven of the eight are answered with a success status; only 08 shows the user anything. The first port logs no error in any of them.

**06 is the expensive one.** "Is the name free?" and "write the file" were one operation on a disk
(`FileMode.CreateNew`). As two requests they leave room for other uploads, and each of the ten users is told that
their scan was saved.

**11 and 12 share a cause.** One answer of `ListObjectsV2` holds at most 1,000 keys and a flag that says there are
more. Nothing fails when the flag is ignored.

### The old files

`aws s3 sync` copies the folder tree into the bucket in one line, and all bytes arrive. Then the first port shows
them:

```
before:  Scan.PDF 2023-06-15 08:00:00, Lieferschein Müller #3.pdf 2021-11-30 23:59:59, Order.pdf 2019-03-04 10:11:12
after:   three files, all with the date and time of the copy, in alphabetical order
```

The time an object was written is set by the store and cannot be set by a client. The upload dates of years of
documents become the day of the migration. And an upload of `scan.pdf` next to the copied `Scan.PDF` is no longer
a second file with a number: it is a second key.

### It depends on the store

The first port passes 5 of 13 on Garage as well, and not the same five. Garage returns listing times with
milliseconds, so 03 passes. SeaweedFS replaces a content type of `application/octet-stream` by one guessed from the
extension, so 02 passes there; Garage stores what it was given, and 02 fails. A port tested against one store
carries that store's habits into the result.

## Step 3: the finished version

[`after/src/Attachments.Api/ObjectStore.cs`](after/src/Attachments.Api/ObjectStore.cs). The endpoints and their
answers did not change. Each guarantee the disk gave is now written down in one place.

```csharp
/// Writes the object only if the key is free. The store decides that, in one request.
public async Task<bool> PutIfAbsent(string key, string name, DateTime uploadedAt, Stream content, CancellationToken stop)
{
    var request = new PutObjectRequest
    {
        BucketName = _bucket, Key = key, InputStream = content, AutoCloseStream = false,
        ContentType = ContentType(name), IfNoneMatch = "*",
    };
    request.Metadata["name"] = Uri.EscapeDataString(name);                 // metadata is ASCII only
    request.Metadata["uploaded-at"] = uploadedAt.ToUniversalTime().ToString("o");
```

- **One name, one file.** `If-None-Match: *` is answered with `412` if the key exists; the upload then tries
  `scan (1).pdf`. Ten simultaneous uploads end as ten files.
- **Upper and lower case.** The key is the name in lower case. The name as uploaded is in the metadata and is what
  the list and the download show.
- **Upload time.** In the metadata, with fractions of a second, set by the application. The copy of the old files
  writes the last write time of each file there, which is what the old application showed.
- **Lists.** Keys are read page by page. Deleting all files of an order deletes page by page.
- **Range requests.** The `Range` header is passed on to the store and its answer is streamed through. The object is
  never held in memory.
- **Deleting what is not there.** One HEAD request before the delete, to keep the 404.
- **Names from other systems.** The last part of the name is taken after either separator.

### The guarantee now depends on the store

A store that does not know `If-None-Match` on a write does not reject the request. It ignores the header and
overwrites. Garage 2.1.0 does exactly that. With the finished version on it, scenario 06 again ends with ten
answers of `201` and one file, and three more scenarios fail with it (9 of 13).

So the application tries it once at start: two conditional writes to the same key, of which the second has to be
refused. On Garage it ends with exit code 1:

```
FATAL The object store accepted a second write to an existing key although the request said If-None-Match: *.
Uploads with the same name would overwrite each other. Refusing to start.
```

### Two things that were not planned

Version 4 of the AWS SDK for .NET adds a checksum trailer to uploads by default. Garage answered every upload with
`400 Invalid payload signature` until that was switched off for stores that are not AWS
(`RequestChecksumCalculation.WHEN_REQUIRED`).

Ten simultaneous uploads of the same name took between two and seven seconds on SeaweedFS, with single conditional
writes waiting whole seconds; a single upload takes milliseconds. The cause was not investigated. The result was correct
every time.

## The copy

```bash
ATTACHMENTS_S3_BUCKET=... dotnet Attachments.Api.dll copy-from-disk D:\Attachments
```

It uses the same conditional write, so it can run once early and again at the switch: the second run copies what
was added in between and skips the rest (`copied 1, skipped 4`). It does not notice a file that was deleted or
replaced on the disk after the first run.

## When this path fits

Moving files to object storage is necessary as soon as the application has to run in more than one copy or on
machines that are replaced, and it is the step in a cloud migration that looks most like a search-and-replace.
Write down first what the folder did: which names are the same name, what happens to the second file, what the
list is sorted by, what a browser may ask for. Run that against the old application on its own operating system,
not on a developer's machine. Then test against the store that will be used, because the stores differ exactly
where the old file system gave its guarantees.

Results: GitHub Actions run [49256687945](https://github.com/chudovo/application-modernization/actions/runs/49256687945)
of 14 December 2026 (Windows Server 2025, Ubuntu 26.04, .NET 10, AWS SDK for .NET 4.1.4.3).

Write-up: [EN](https://legacymodernizationhub.com/cases/local-disk-to-object-storage/),
[DE](https://legacy-modernisierung.de/fallbeispiele/lokale-festplatte-zu-object-storage/)
