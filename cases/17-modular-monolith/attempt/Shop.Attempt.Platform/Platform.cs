using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Shop.Attempt.Platform;

/// <summary>A request the shop refuses: the HTTP status and a short code for the client.</summary>
public sealed class Refused(int status, string error) : Exception(error)
{
    public int Status { get; } = status;
    public string Error { get; } = error;
}

public interface IEventHandler<in TEvent>
{
    Task HandleAsync(TEvent occurred);
}

public sealed class Events(IServiceProvider services)
{
    public async Task PublishAsync<TEvent>(TEvent occurred)
    {
        foreach (var handler in services.GetServices<IEventHandler<TEvent>>()) await handler.HandleAsync(occurred);
    }
}

public static class Platform
{
    public static RouteGroupBuilder WithRefusals(this RouteGroupBuilder group)
    {
        group.AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (Refused refused) { return Results.Json(new { error = refused.Error }, statusCode: refused.Status); }
        });
        return group;
    }
}
