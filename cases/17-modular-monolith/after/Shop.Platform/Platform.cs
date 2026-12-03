using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Shop.Platform;

/// <summary>A request the shop refuses: the HTTP status and a short code for the client.</summary>
public sealed class Refused(int status, string error) : Exception(error)
{
    public int Status { get; } = status;
    public string Error { get; } = error;
}

public static class Platform
{
    public static IServiceCollection AddShopPlatform(this IServiceCollection services, string connectionString)
    {
        services.AddSingleton(NpgsqlDataSource.Create(connectionString));
        services.AddScoped<UnitOfWork>();
        services.AddScoped<Events>();
        return services;
    }

    /// <summary>
    /// Every endpoint of the group runs in one unit of work. It is committed before the response is written,
    /// and rolled back when any module refuses the request, whichever module started it.
    /// </summary>
    public static RouteGroupBuilder InUnitOfWork(this RouteGroupBuilder group)
    {
        group.AddEndpointFilter(async (context, next) =>
        {
            var work = context.HttpContext.RequestServices.GetRequiredService<UnitOfWork>();
            try
            {
                var result = await next(context);
                await work.CommitAsync();
                return result;
            }
            catch (Refused refused)
            {
                await work.RollbackAsync();
                return Results.Json(new { error = refused.Error }, statusCode: refused.Status);
            }
        });
        return group;
    }
}
