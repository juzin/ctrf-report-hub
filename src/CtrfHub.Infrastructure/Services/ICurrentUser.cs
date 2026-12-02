namespace CtrfHub.Infrastructure.Services;

/// <summary>
/// The only way application code learns who is acting. In AUTH_MODE=none it is always the built-in
/// anonymous admin; once login exists the same interface returns the real user.
/// </summary>
public interface ICurrentUser
{
    string Name { get; }
}

/// <summary>
/// Lets a caller that works outside an HTTP request (a Blazor circuit using its own service scope)
/// say who the user is for that scope.
/// </summary>
public sealed class CurrentUserOverride
{
    public string? Name { get; set; }
}
