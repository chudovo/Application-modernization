using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Shop.Tests;

/// <summary>
/// One or several instances of the shop, as behind a load balancer without sticky sessions: every request of a
/// browser goes to the next instance in turn.
/// </summary>
public sealed class RunningShop : IAsyncDisposable
{
    private readonly List<(WebApplication App, string Address)> _instances = [];
    private readonly List<HttpClient> _browsers = [];
    private int _next;

    public int Instances => _instances.Count;

    /// <summary>Starts one more instance on a free local port.</summary>
    public async Task<WebApplication> AddInstanceAsync(Func<Action<WebApplicationBuilder>, WebApplication> build, Action<WebApplicationBuilder>? configure = null)
    {
        var app = build(builder =>
        {
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            configure?.Invoke(builder);
        });
        await app.StartAsync();
        _instances.Add((app, app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()));
        return app;
    }

    public async Task StopInstanceAsync(int index)
    {
        await _instances[index].App.DisposeAsync();
        _instances.RemoveAt(index);
    }

    /// <summary>A browser: keeps its cookies, and each of its requests lands on the next instance.</summary>
    public HttpClient NewBrowser()
    {
        var browser = new HttpClient(new RoundRobin(this, new HttpClientHandler { CookieContainer = new CookieContainer() })) { BaseAddress = new Uri("http://127.0.0.1") };
        _browsers.Add(browser);
        return browser;
    }

    private sealed class RoundRobin(RunningShop shop, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var instance = shop._instances[(int)((uint)Interlocked.Increment(ref shop._next) % shop._instances.Count)];
            request.RequestUri = new Uri(new Uri(instance.Address), request.RequestUri!.PathAndQuery);
            return base.SendAsync(request, cancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var browser in _browsers) browser.Dispose();
        foreach (var (app, _) in _instances) await app.DisposeAsync();
    }
}
