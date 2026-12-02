using System.Security.Claims;
using System.Text.Encodings.Web;
using CtrfHub.Infrastructure.Auth;
using CtrfHub.Infrastructure.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.Options;

namespace CtrfHub.Api.Auth;

public static class AuthSetup
{
    public const string NoAuthScheme = "NoAuth";
    public const string AnonymousUser = "anonymous";

    /// <summary>
    /// Registers the standard ASP.NET Core authentication/authorization pipeline.
    /// <c>AUTH_MODE=none</c> (the only mode in v1) signs every request in as a built-in anonymous admin.
    /// Adding login later means registering a real scheme here (OIDC for the UI, API keys for CI).
    /// </summary>
    public static IServiceCollection AddCtrfHubAuth(this IServiceCollection services, IConfiguration config)
    {
        var mode = (config["AUTH_MODE"] ?? "none").ToLowerInvariant();
        if (mode != "none")
            throw new InvalidOperationException($"AUTH_MODE '{mode}' is not supported yet. Use 'none'.");

        services.AddAuthentication(NoAuthScheme)
            .AddScheme<AuthenticationSchemeOptions, NoAuthHandler>(NoAuthScheme, null);

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(null)
            .AddPermissionPolicies();

        services.AddCascadingAuthenticationState();
        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();
        return services;
    }

    private static AuthorizationBuilder AddPermissionPolicies(this AuthorizationBuilder builder)
    {
        foreach (var permission in Policies.All)
            builder.AddPolicy(permission, p => p.RequireAuthenticatedUser().RequireClaim(Policies.PermissionClaim, permission));
        return builder;
    }
}

/// <summary>
/// Signs every request in as the anonymous admin. An <c>Authorization: Bearer</c> header is accepted and
/// ignored, so CI pipelines can send their future project token today without breaking.
/// </summary>
internal sealed class NoAuthHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, AuthSetup.AnonymousUser),
            new(ClaimTypes.Name, AuthSetup.AnonymousUser),
            new(ClaimTypes.Role, "admin"),
        };
        claims.AddRange(Policies.All.Select(p => new Claim(Policies.PermissionClaim, p)));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name, ClaimTypes.Name, ClaimTypes.Role));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
    }
}

/// <summary>Current user from the HTTP request, or from the Blazor circuit's authentication state.</summary>
internal sealed class CurrentUser(IHttpContextAccessor http, IServiceProvider services, CurrentUserOverride userOverride) : ICurrentUser
{
    public string Name
    {
        get
        {
            if (userOverride.Name is { } overridden) return overridden;
            if (http.HttpContext?.User.Identity is { IsAuthenticated: true, Name: { } name }) return name;
            var state = services.GetService<AuthenticationStateProvider>();
            var task = state?.GetAuthenticationStateAsync();
            if (task is { IsCompletedSuccessfully: true } && task.Result.User.Identity?.Name is { } circuitName) return circuitName;
            return AuthSetup.AnonymousUser;
        }
    }
}
