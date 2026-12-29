#if DEBUG
using TodoApi.Services;

namespace TodoApi.Auth;

/// <summary>
/// Accepts "Authorization: Dev {name}" so the app can run locally without an app registration.
/// Compiled out of Release builds, so it can never be enabled in Azure.
/// </summary>
public sealed class DevelopmentAuthenticator : IAuthenticator
{
    public Task<CurrentUser> AuthenticateAsync(string? authorizationHeader)
    {
        const string scheme = "Dev ";
        if (authorizationHeader?.StartsWith(scheme, StringComparison.Ordinal) != true)
        {
            throw ApiException.Unauthorized();
        }

        var name = Uri.UnescapeDataString(authorizationHeader[scheme.Length..].Trim());
        return Task.FromResult(new CurrentUser(
            TokenAuthenticator.UserIdFor("dev", name.ToLowerInvariant()), name, $"{name.ToLowerInvariant()}@example.com"));
    }
}
#endif
