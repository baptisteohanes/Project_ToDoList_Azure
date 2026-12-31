using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IdentityModel.Validators;
using TodoApi.Services;

namespace TodoApi.Auth;

public sealed record CurrentUser(string Id, string Name, string? Email);

public interface IAuthenticator
{
    /// <exception cref="ApiException">The request carries no valid token.</exception>
    Task<CurrentUser> AuthenticateAsync(string? authorizationHeader);
}

/// <summary>Validates Microsoft identity platform v2.0 access tokens issued for this API.</summary>
public sealed class TokenAuthenticator(
    string? clientId,
    BaseConfigurationManager metadata,
    ILogger<TokenAuthenticator> logger) : IAuthenticator
{
    public const string Authority = "https://login.microsoftonline.com/common/v2.0";
    public const string RequiredScope = "access_as_user";

    /// <summary>The same sign-in, in the version whose metadata MCP clients can verify. Issues the same tokens.</summary>
    public const string McpAuthority = "https://login.microsoftonline.com/common/oauth21/2026-08";

    private readonly JsonWebTokenHandler handler = new() { MapInboundClaims = false };

    public async Task<CurrentUser> AuthenticateAsync(string? authorizationHeader)
    {
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new ApiException(503, "auth_not_configured", "Sign-in is not configured on the server.");
        }

        const string scheme = "Bearer ";
        if (authorizationHeader?.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) != true)
        {
            throw ApiException.Unauthorized();
        }

        var parameters = new TokenValidationParameters
        {
            ConfigurationManager = metadata,
            ValidAudiences = [clientId, $"api://{clientId}"],
            IssuerValidator = ValidateIssuer,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
        };
        parameters.EnableAadSigningKeyIssuerValidation();

        var result = await handler.ValidateTokenAsync(authorizationHeader[scheme.Length..].Trim(), parameters);
        if (!result.IsValid)
        {
            logger.LogInformation("Rejected token: {Reason}", result.Exception?.GetType().Name);
            throw ApiException.Unauthorized();
        }

        var identity = result.ClaimsIdentity;
        if (identity.FindFirst("scp")?.Value.Split(' ').Contains(RequiredScope) != true)
        {
            throw new ApiException(403, "missing_scope", $"The token lacks the {RequiredScope} scope.");
        }

        return FromClaims(identity);
    }

    /// <summary>Accepts any tenant, but only when the issuer matches the token's own tenant id.</summary>
    private static string ValidateIssuer(string issuer, SecurityToken token, TokenValidationParameters parameters)
    {
        var tenant = (token as JsonWebToken)?.TryGetClaim("tid", out var claim) == true ? claim.Value : null;
        return Guid.TryParse(tenant, out _) && issuer == $"https://login.microsoftonline.com/{tenant}/v2.0"
            ? issuer
            : throw new SecurityTokenInvalidIssuerException("The issuer does not match the tenant.");
    }

    /// <summary>
    /// Users are keyed on tenant + object id only: names and email addresses can change or be reused,
    /// so they are display data and never take part in authorization.
    /// </summary>
    private static CurrentUser FromClaims(ClaimsIdentity identity)
    {
        var tenant = identity.FindFirst("tid")?.Value;
        var subject = identity.FindFirst("oid")?.Value;
        if (string.IsNullOrEmpty(tenant) || string.IsNullOrEmpty(subject))
        {
            throw ApiException.Unauthorized();
        }

        var email = identity.FindFirst("preferred_username")?.Value ?? identity.FindFirst("email")?.Value;
        var name = identity.FindFirst("name")?.Value;
        return new(UserIdFor(tenant, subject), string.IsNullOrWhiteSpace(name) ? email ?? "User" : name, email);
    }

    /// <summary>Opaque id, safe to use as a document key and to show to the people a list is shared with.</summary>
    internal static string UserIdFor(string tenant, string subject) =>
        "u" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{tenant}:{subject}")))[..40];
}
