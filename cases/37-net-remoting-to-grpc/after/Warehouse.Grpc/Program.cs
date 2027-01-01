using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Warehouse.Grpc;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

int port = Settings.Int("PORT", 5085);
X509Certificate2 certificate = Certificate.ForLocalhost(Environment.GetEnvironmentVariable("CERT_FILE"));
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, port, listen =>
{
    listen.Protocols = HttpProtocols.Http2;
    listen.UseHttps(certificate);
}));

// A gRPC service object is created for every call. Whatever has to outlive a call is registered here, once.
builder.Services.AddSingleton<Stock>();
builder.Services.AddSingleton<PickLists>();
builder.Services.AddSingleton<AuditLog>();
builder.Services.AddHostedService(services => services.GetRequiredService<AuditLog>());
builder.Services.AddGrpc(grpc => grpc.Interceptors.Add<Errors>());

var app = builder.Build();
app.MapGrpcService<WarehouseService>();
app.MapGrpcService<PickListService>();
app.Services.GetRequiredService<PickLists>(); // starts the sweep of idle lists
Console.WriteLine($"Warehouse on https://localhost:{port}, idle time of a pick list {Settings.Int("LEASE_SECONDS", 300)} s, .NET {Environment.Version}, {TimeZoneInfo.Local.Id}");
app.Run();

namespace Warehouse.Grpc
{
    public static class Settings
    {
        public static int Int(string name, int fallback) =>
            int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;
    }

    public static class Certificate
    {
        /// <summary>
        /// A certificate for this start of the server, written to a file the client is given. It stands for the
        /// certificate of the company's own authority; the HTTP/2 client of .NET Framework does not work without TLS.
        /// </summary>
        public static X509Certificate2 ForLocalhost(string publicFile)
        {
            using RSA key = RSA.Create(2048);
            var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var names = new SubjectAlternativeNameBuilder();
            names.AddDnsName("localhost");
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            using X509Certificate2 created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
            if (publicFile != null) File.WriteAllBytes(publicFile, created.Export(X509ContentType.Cert));
            return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pfx), null);
        }
    }
}
