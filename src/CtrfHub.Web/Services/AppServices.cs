using CtrfHub.Infrastructure.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace CtrfHub.Web.Services;

/// <summary>
/// Runs application services in a fresh DI scope per call. A Blazor circuit lives for a long time and
/// may run several handlers at once, which a single shared DbContext cannot handle.
/// The circuit's user is passed into the new scope.
/// </summary>
public sealed class AppServices(IServiceScopeFactory scopes, AuthenticationStateProvider auth)
{
    public async Task<T> Run<TService, T>(Func<TService, Task<T>> action) where TService : notnull
    {
        await using var scope = await CreateScopeAsync();
        return await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public async Task Run<TService>(Func<TService, Task> action) where TService : notnull
    {
        await using var scope = await CreateScopeAsync();
        await action(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private async Task<AsyncServiceScope> CreateScopeAsync()
    {
        var scope = scopes.CreateAsyncScope();
        // Read on every call, so a later change of the circuit's user is picked up.
#pragma warning disable BL0013
        var state = await auth.GetAuthenticationStateAsync();
#pragma warning restore BL0013
        scope.ServiceProvider.GetRequiredService<CurrentUserOverride>().Name = state.User.Identity?.Name;
        return scope;
    }
}
