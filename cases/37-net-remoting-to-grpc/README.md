# Case 37: .NET Remoting to gRPC

A warehouse server that a desktop client calls over .NET Remoting, and the same server as a gRPC service on
.NET 10. The client keeps the interface it has always called, `IWarehouse`. Behind it a class that speaks gRPC
takes the place of the transparent proxy.

.NET Remoting does not exist outside .NET Framework, so the server cannot move to .NET 10 with it. The usual
advice is gRPC, and the usual first step is a `.proto` file with one rpc for every method and one message for
every class. That compiles quickly. What it leaves out is everything .NET Remoting did without being asked: it
sent `null`, subclasses, object graphs and exceptions as they were, kept one server object alive for all
callers and dropped others when their lease ran out, carried the name of the user along with every call, and
let the server call the client.

Twenty-seven checks are written against `IWarehouse` and do not know what is on the other side. They run
against the remoted server on .NET Framework 4.8, against a first port that is kept in the repository, and
against the finished gRPC service, the last one from a .NET Framework 4.8 client and from a .NET 10 client.

| | Before | After |
|---|---|---|
| Server | console host on .NET Framework 4.8, `TcpChannel`, binary formatter | ASP.NET Core gRPC on .NET 10, HTTP/2 with TLS, Windows or Linux |
| Client | .NET Framework 4.8, `Activator.GetObject` | the same client code; `GrpcWarehouse.Connect` returns the `IWarehouse` (`WinHttpHandler` on .NET Framework) |
| What crosses the wire | whatever is `[Serializable]`, as an object graph | the messages of `warehouse.proto` |
| The state of the warehouse | fields of one remoted singleton | a singleton registered in the host; a service object lives for one call |
| A pick list | an object on the server, the client holds a reference, a lease ends it | an id, an idle time, a sweep that gives the held stock back |
| An error | the exception object of the server, stack trace included | a status code and trailers, turned back into the same exception types |
| Who is calling | the logical call context, sent with every call | a header, set in one place of the client |
| Server to client | the server calls a listener object of the client | a server stream; the first message confirms the subscription |
| `[OneWay]` | the client does not wait and never sees a failure | the server queues and answers at once; the client does not wait for the answer |
| 6 MB as a return value | `byte[]` | a stream of 64 KB chunks |
| A call that takes long | is waited for, without limit | ends after 5 s with `TimeoutException`; the server stops working on it |

## Layout

```
contracts/Warehouse.Contracts/        IWarehouse, IPickList, IStockListener and the [Serializable] types: the assembly
                                      client and server share. Built for net48 and net10.0; one exception type was added
before/Warehouse.Server/              the remoted server: a singleton, a pick list object, 407 lines
first-port/Warehouse.FirstPort.Client/  the first port: warehouse.proto and IWarehouse over it, rpc for method
first-port/Warehouse.Grpc/            the first port of the server
after/Warehouse.Client/               warehouse.proto, the conversions, GrpcWarehouse: IWarehouse over gRPC (net48 and net10.0)
after/Warehouse.Grpc/                 the finished server
checks/                               the 27 checks and four timings, built for net48 and net10.0
scripts/check.ps1, scripts/check.sh   start a server, run the checks against it, stop it
```

## The server

A wholesaler for fasteners. The client looks up articles, asks for a quote, reserves stock, fills a pick list
line by line and commits it, listens for stock changes, writes audit entries and loads data sheets.

```csharp
public interface IWarehouse
{
    Article Find(string number);                          // null when unknown
    Article[] Search(string text, int max, out int total);
    decimal Quote(string number, int quantity);
    Reservation Reserve(string number, int quantity);     // throws InsufficientStockException
    Reservation[] Reservations();
    IPickList OpenPickList(string customer);              // an object that stays on the server
    void Subscribe(IStockListener listener);              // the server calls the client
    void Unsubscribe(IStockListener listener);
    [OneWay] void Audit(string text);
    string[] AuditTrail();
    byte[] DataSheet(string number);
}
```

The host is what such hosts look like: a `TcpChannel` with `TypeFilterLevel.Full` (without it the server refuses
the listener a client passes in), `CustomErrorsMode.Off` (otherwise callers on other machines get a generic
error instead of the exception), a singleton that overrides `InitializeLifetimeService` to return `null`
(otherwise it is replaced by a new, empty one after five idle minutes).

## The checks

24 checks describe what a client can observe. Three more (D1 to D3) describe behavior of the old server that
the finished version changes on purpose.

| | Checks |
|---|---|
| A1–A6 | fields of an article, search with an `out` parameter, quote, reservation, a pick list, 50 parallel reservations of the last 30 pieces |
| N1, N2 | `null` for an unknown article; a remark that is `null` and one that is `""` |
| M1 | a `decimal` keeps its decimal places: 10.50 is shown as 10.50 |
| T1 | a calendar day stays the day it is |
| P1 | a `BundleArticle` arrives as a `BundleArticle` |
| G1, G2 | a line points back to its summary; two lines with one article share one object |
| X1, X2 | `InsufficientStockException` with its figures; `ArgumentException` with `ParamName` |
| S1 | reservations are numbered one after the other |
| U1 | the server knows the user, also one called Jörg Weiß |
| L1, L2 | a pick list in use outlives its idle time; an idle one is gone |
| E1, E2 | subscribe, reserve at once, be told, 50 rounds; 40 reservations from 8 threads give 40 events |
| O1, O2 | `Audit` returns at once and the entry appears a second later; a failing `Audit` does not fail the caller |
| B1 | a data sheet of 6 MB arrives complete |
| D1–D3 | the stock of an expired pick list stays held; a server fault arrives as the server's exception; a call that takes 8 s is waited for |

The lease of a remoted pick list and the idle time of its successor are 300 s by default. The checks run all
servers with `LEASE_SECONDS=3`.

## Results

GitHub Actions run [53121151602](https://github.com/chudovo/application-modernization/actions/runs/53121151602):
Windows Server 2025 (10.0.26100) with .NET Framework 4.8.1 (4.8.9366), Ubuntu 26.04, .NET 10.0.16, time zone
W. Europe Standard Time / Europe/Berlin on both.

| Server | Client | Contract (24) | Differences (3) |
|---|---|---|---|
| .NET Remoting, .NET Framework 4.8 | .NET Framework 4.8 | 24 | 3 |
| first port, .NET 10 on Windows | .NET 10 | 8 | 2 |
| first port, .NET 10 on Windows | .NET Framework 4.8 | 8 | 2 |
| first port, .NET 10 on Linux | .NET 10 | 8 | 2 |
| finished version, .NET 10 on Windows | .NET Framework 4.8 | 24 | 0 |
| finished version, .NET 10 on Windows | .NET 10 | 24 | 0 |
| finished version, .NET 10 on Linux | .NET 10 | 24 | 0 |

The build is green only if the remoted server passes everything, the finished version fails exactly D1 D2 D3,
and the first port fails exactly N1 N2 M1 T1 P1 G1 G2 X1 X2 S1 U1 L2 O1 O2 B1 D2. E1 and E2 depend on timing
and are allowed to go either way for the first port; E1 failed in every run, E2 in none.

## The first port: 8 of 24

The first port has one rpc per method, one message per class and for every field the type that looked closest.
It passes A1 to A6, L1 and E2. A demonstration with one client, one article and one reservation works.

### What the formatter sent as it was (7)

```proto
message Article {
  string number = 1;
  string name = 2;
  double price = 3;
  int32 available = 4;
  google.protobuf.Timestamp available_from = 5;
  string remark = 6;
}
```

- **N1.** A handler must not return `null`, so `Find` returns an empty `Article` for an unknown number. The
  client code converts it and falls over the time stamp that is not there: `NullReferenceException`. Had it
  not, every `if (article == null)` in the client would have taken the wrong branch.
- **N2.** A `string` field refuses `null`, so the server sends `item.Remark ?? ""`. The client can no longer
  tell "nobody wrote a remark" from "somebody cleared it".
- **M1.** `double` carries the value of 10.50 but not its two decimal places. The client shows `10.5`.
- **T1.** `Timestamp.FromDateTime` refuses a `DateTime` that is not UTC, so the server calls
  `ToUniversalTime()` first. `available_from` of 1 March 2027 arrives as `2027-02-28 23:00`. On a machine set to
  UTC this check passes, which is how it gets through a build server.
- **P1.** A message has no subclasses. The bundle arrives as a plain `Article`, its components are gone, and
  `article is BundleArticle` is false without any error.
- **G1, G2.** A message is a tree. The back reference from a line to its summary is `null`, and two lines with
  the same article hold two copies of it.

### What the remoting infrastructure did (6)

- **X1, X2.** An exception in a handler becomes `StatusCode.Unknown` with the text "Exception was thrown by
  handler." The client's `catch (InsufficientStockException e)` with `e.Available` never runs.
- **S1.** `private int nextReservation = 1;` was a field of the remoted singleton. A gRPC service object is
  created for every call: every reservation gets number 1.
- **U1.** The client sets `CurrentUser.Name` once after sign-in, and the logical call context of
  .NET Framework sent it with every call. No method has a parameter for it, so nothing in the `.proto` file
  reminds anybody. Every reservation is made by `""`.
- **L2.** The pick list was an object with a lease. The first port keeps the lists in a dictionary by id, and
  nothing ever takes one out.
- **E1.** `Subscribe` was a call: when it returned, the listener was registered. Opening a stream returns
  before the server has seen it. Of 50 rounds "subscribe, then reserve at once", the event was missing in 5
  (.NET 10 client, Windows and Linux) and in 21 (.NET Framework client).

### What a single call could do (3)

- **O1, O2.** Without `[OneWay]`, `Audit` waits the second the server needs (1,004 ms) and a failure reaches
  the caller. `Audit(null)` already fails in the client, in the setter of the message.
- **B1.** The data sheet of 6 MB exceeds the 4 MB a gRPC client accepts as one message by default:
  `ResourceExhausted`.

Of the three differences the first port keeps two: stock of an abandoned list stays held (D1), and a slow call
is waited for (D3), since a gRPC call has no deadline unless the caller sets one.

## The finished version

The client code does not change. Where it called `Activator.GetObject`, it calls `GrpcWarehouse.Connect` and
receives an `IWarehouse`. The class is 258 lines and contains what the proxy used to do.

**Values.** `Find` returns a `FindReply` whose `article` field is set or not. `remark` is `optional`, so it has
presence. A `decimal` travels as its digits and its scale, a calendar day as year, month and day, a moment as a
`Timestamp`. A bundle is a field that is set or not.

```proto
message Decimal { sint64 unscaled = 1; uint32 scale = 2; }   // 10.50 stays 10.50
message Date    { int32 year = 1; int32 month = 2; int32 day = 3; }

message Article {
  string number = 1;
  string name = 2;
  Decimal price = 3;
  int32 available = 4;
  Date available_from = 5;
  optional string remark = 6; // optional: null and "" are two different answers
  Bundle bundle = 7;          // set: the article is a BundleArticle
}
```

**The graph.** A summary sends every article once and the lines refer to it by position. The client puts the
graph together again, back references included.

**Errors.** One interceptor on the server turns the exceptions of the domain into a status code and trailers;
the client turns them back. Anything else is logged on the server and reaches the client as `Internal` without
detail.

```csharp
InsufficientStockException stock => new RpcException(new Status(StatusCode.FailedPrecondition, stock.Message), new Metadata
{
    { "x-error", "insufficient-stock" }, { "x-number", stock.Number },
    { "x-requested", stock.Requested.ToString() }, { "x-available", stock.Available.ToString() },
}),
```

**State.** `Stock`, `PickLists` and `AuditLog` are registered as singletons. The service classes hold no state.

**The user.** `GrpcWarehouse` adds the header `x-user-bin` to every call from `CurrentUser.Name`; a header
ending in `-bin` carries bytes, so Jörg Weiß arrives intact. As before, this is a name the client states, not
proof of identity.

**Pick lists.** The client holds an id. Every call moves the time of last use, a sweep closes the lists that
have been idle for `LEASE_SECONDS`. A closed list answers `NotFound`, which the client turns into
`PickListGoneException`; the remoted server answered with a `RemotingException`.

**Listeners.** `Watch` is a server stream. The server registers the subscriber, then sends a first message;
`Subscribe` in the client returns when that message has arrived. Changes go through a bounded channel per
subscriber and one loop writes them to the stream, in the order they happened. In 50 of 50 rounds the event
arrived, with both clients.

**Audit.** The server puts the entry into a queue and answers; the client starts the call and does not wait.
`Audit` returned after 1 to 2 ms. Failures are counted in `GrpcWarehouse.AuditFailures`, which nobody could do
before.

**Large values.** The data sheet is a stream of 64 KB chunks.

## Three differences

- **D1.** When the lease of a remoted pick list ran out, the object was dropped and nothing told it. The 7
  pieces it held stayed held until the server was restarted. The sweep of the finished version releases them.
- **D2.** The remoted server sent a `DivideByZeroException` from its own code to the client, with the server's
  stack trace. The finished version sends `Internal` and keeps the rest in its log.
- **D3.** A .NET Remoting call waits as long as the server takes. `GrpcWarehouse` sets a deadline of 5 s on
  every call (60 s for a data sheet); the client gets a `TimeoutException`, and the server's handler is
  cancelled.

Not covered by a check: the remoted server called a listener inside `Reserve`, so the event had arrived when
`Reserve` returned. With a stream it arrives shortly after.

## Timings

Same machine, loopback, from the run above. These are single runs on a shared build machine.

| | Remoting, net48 client | gRPC, net48 client | gRPC, .NET 10 client (Windows) | gRPC, .NET 10 client (Linux) |
|---|---|---|---|---|
| 2,000 calls of `Find`, one after the other | 251 ms | 2,162 ms | 1,041 ms | 488 ms |
| 500 searches returning 40 articles | 163 ms | 544 ms | 320 ms | 205 ms |
| a pick list of 200 lines, line by line | 27 ms | 223 ms | 113 ms | 50 ms |
| the data sheet of 6 MB | 20 ms | 37 ms | 31 ms | 22 ms |

A small call over gRPC took four to nine times as long as over the TCP channel: 0.13 ms against 0.52 ms and
1.08 ms. The TCP channel here has no encryption and no authentication; the gRPC calls go through TLS and
HTTP/2. A client that makes 200 calls to fill a list notices this on a real network. The interface was left
as it is in this case; a method that takes all lines at once would be the next step.

## What is verified, and what is not

Verified in the run above:

- the remoted server and its client on .NET Framework 4.8.1 on Windows, all 27 checks;
- the finished gRPC server on Windows and on Linux;
- a .NET Framework 4.8 client calling the .NET 10 gRPC server through `WinHttpHandler`, unary calls and server
  streams, on Windows Server 2025;
- that the first port fails the checks listed above, with both clients.

Not verified:

- two machines. Everything runs over loopback. Latency, lost connections, keep-alive, a load balancer in front
  of HTTP/2 and reconnecting a `Watch` stream after a break are not exercised.
- the old and the new server side by side. The case shows the client working against either; a period in which
  some clients use Remoting and others gRPC against one shared state is not built.
- a production certificate. The server creates a certificate at every start and writes it to a file the client
  pins. That stands for a certificate of the company's authority.
- authentication. The user name is a header the client sets, as the call context was. Neither version proves
  who is calling.
- more than one instance of the server. Pick lists, subscriptions and the audit queue live in the memory of
  one process, as they did.
- other Windows versions. According to Microsoft's documentation `WinHttpHandler` needs Windows Server 2019 or
  Windows 11 for gRPC over HTTP/2 and supports it only over TLS; older clients would need gRPC-Web, which is
  not part of the case.
- decimals with more digits than a 64-bit integer holds; `Convert.ToWire` throws for them.
- client-activated objects registered in a configuration file, sponsors, `SoapFormatter`, the HTTP channel and
  hosting in IIS. The case uses a `TcpChannel` with the binary formatter.
- ASMX web services. They speak SOAP, and case 02 covers a SOAP service.

## Run it

Windows, with the .NET 10 SDK and .NET Framework 4.8:

```powershell
dotnet build before/Warehouse.Server -c Release
dotnet build first-port/Warehouse.Grpc -c Release
dotnet build after/Warehouse.Grpc -c Release
dotnet build checks -c Release

scripts/check.ps1 remoting net48
scripts/check.ps1 after net48 -Expect "D1,D2,D3"
scripts/check.ps1 after net10.0 -Expect "D1,D2,D3"
scripts/check.ps1 first-port net10.0
```

Linux or macOS, the gRPC versions only:

```bash
dotnet build first-port/Warehouse.Grpc -c Release && dotnet build after/Warehouse.Grpc -c Release
dotnet build checks -c Release -f net10.0
TZ=Europe/Berlin scripts/check.sh after D1,D2,D3
TZ=Europe/Berlin scripts/check.sh first-port
```

## Write-up

- English: [From .NET Remoting to gRPC](https://legacymodernizationhub.com/cases/net-remoting-to-grpc-migration/)
- German: [Von .NET Remoting zu gRPC](https://legacy-modernisierung.de/fallbeispiele/net-remoting-zu-grpc-migration/)
