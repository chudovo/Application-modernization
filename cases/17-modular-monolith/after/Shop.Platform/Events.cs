using Microsoft.Extensions.DependencyInjection;

namespace Shop.Platform;

/// <summary>
/// Something a module announces without knowing who listens. The handlers run in the same request and the same
/// transaction as the code that published the event: either both happen or neither.
/// </summary>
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
