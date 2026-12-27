using FaceMarq.Core.Access;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FaceMarq.Platform;

/// <summary>One area of the product: its services and its part of the API.</summary>
public interface IModule
{
    string Name { get; }
    void AddServices(IServiceCollection services, IConfiguration config) { }
    void Map(IEndpointRouteBuilder api);
}

/// <summary>What an endpoint asks for. Without it, being signed in is enough.</summary>
public sealed record Access(string[] AnyOf, bool Open = false);

public static class AccessExtensions
{
    /// <summary>The user needs at least one of these permissions.</summary>
    public static T Needs<T>(this T endpoint, params string[] anyOf) where T : IEndpointConventionBuilder
    {
        foreach (var key in anyOf)
            if (Permissions.All.All(p => p.Key != key)) throw new ArgumentException($"There is no permission '{key}'");
        return endpoint.WithMetadata(new Access(anyOf));
    }

    /// <summary>Works without signing in. The endpoint has to protect itself.</summary>
    public static T Open<T>(this T endpoint) where T : IEndpointConventionBuilder => endpoint.WithMetadata(new Access([], true));

    /// <summary>Only for the signed-in person's own data; no permission needed.</summary>
    public static T OwnData<T>(this T endpoint) where T : IEndpointConventionBuilder => endpoint.WithMetadata(new Access([]));
}

/// <summary>A mistake the user can act on. The message is shown as it is, next to the field if one is named.</summary>
public sealed class Problem(string message, string? fieldName = null, int status = 400) : Exception(message)
{
    public string? Field => fieldName;
    public int Status => status;
    public static Problem NotFound(string what) => new($"This {what} does not exist, or it belongs to a unit you cannot see.", status: 404);
}

public sealed record Page<T>(IReadOnlyList<T> Rows, int Total);
public sealed record Created(long Id);
