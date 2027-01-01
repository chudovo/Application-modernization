using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Warehouse.FirstPort.Server;

var builder = WebApplication.CreateBuilder(args);
builder.Logging.SetMinimumLevel(LogLevel.Critical); // the first port throws on purpose, many times

int port = Settings.Int("PORT", 5086);
X509Certificate2 certificate = Certificate.ForLocalhost(Environment.GetEnvironmentVariable("CERT_FILE"));
builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, port, listen =>
{
    listen.Protocols = HttpProtocols.Http2;
    listen.UseHttps(certificate);
}));

builder.Services.AddSingleton<Store>();
builder.Services.AddGrpc();

var app = builder.Build();
app.MapGrpcService<WarehouseGrpcService>();
Console.WriteLine($"Warehouse (first port) on https://localhost:{port}, .NET {Environment.Version}, {TimeZoneInfo.Local.Id}");
app.Run();

namespace Warehouse.FirstPort.Server
{
    public static class Settings
    {
        public static int Int(string name, int fallback) =>
            int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;
    }

    public static class Certificate
    {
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
