using System.Security.Cryptography;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using TodoApi.Auth;
using TodoApi.Services;
using Xunit;

namespace TodoApi.Tests;

public sealed class TokenAuthenticatorTests
{
    private const string ClientId = "11111111-1111-1111-1111-111111111111";
    private const string PersonalAccounts = "9188040d-6c67-4c5b-b112-36a304b66dad";
    private const string OtherTenant = "22222222-2222-2222-2222-222222222222";

    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "key" };

    [Fact]
    public async Task Accepts_a_personal_account_token()
    {
        var user = await Authenticate(Token());

        Assert.Equal(("Ada", "ada@example.com"), (user.Name, user.Email));
        Assert.Equal(TokenAuthenticator.UserIdFor(PersonalAccounts, "oid-1"), user.Id);
    }

    [Fact]
    public async Task Same_object_id_in_another_tenant_is_another_user() =>
        Assert.NotEqual((await Authenticate(Token())).Id, (await Authenticate(Token(tenant: OtherTenant))).Id);

    [Fact]
    public Task Rejects_another_audience() => AssertRejected(401, Token(audience: "another-app"));

    [Fact]
    public Task Rejects_an_issuer_of_another_tenant() =>
        AssertRejected(401, Token(issuer: $"https://login.microsoftonline.com/{OtherTenant}/v2.0"));

    [Fact]
    public Task Rejects_a_foreign_issuer() =>
        AssertRejected(401, Token(issuer: $"https://evil.example.com/{PersonalAccounts}/v2.0"));

    [Fact]
    public Task Rejects_an_expired_token() => AssertRejected(401, Token(expires: DateTime.UtcNow.AddHours(-1)));

    [Fact]
    public Task Rejects_a_forged_signature() =>
        AssertRejected(401, Token(key: new RsaSecurityKey(RSA.Create(2048)) { KeyId = "key" }));

    [Fact]
    public Task Rejects_a_token_without_the_scope() => AssertRejected(403, Token(scope: "User.Read"));

    [Theory]
    [InlineData(null)]
    [InlineData("Dev alice")]
    [InlineData("Bearer not-a-token")]
    public async Task Rejects_other_headers(string? header) =>
        Assert.Equal(401, (await Assert.ThrowsAsync<ApiException>(() => Create().AuthenticateAsync(header))).Status);

    private static TokenAuthenticator Create()
    {
        var jwk = JsonWebKeyConverter.ConvertFromRSASecurityKey(new RsaSecurityKey(Key.Rsa.ExportParameters(false)) { KeyId = "key" });
        jwk.AdditionalData["issuer"] = "https://login.microsoftonline.com/{tenantid}/v2.0";
        var configuration = new OpenIdConnectConfiguration { JsonWebKeySet = new() { Keys = { jwk } } };
        configuration.SigningKeys.Add(jwk);
        return new(
            ClientId,
            new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration),
            NullLogger<TokenAuthenticator>.Instance);
    }

    private static Task<CurrentUser> Authenticate(string token) => Create().AuthenticateAsync($"Bearer {token}");

    private static async Task AssertRejected(int status, string token) =>
        Assert.Equal(status, (await Assert.ThrowsAsync<ApiException>(() => Authenticate(token))).Status);

    private static string Token(
        string tenant = PersonalAccounts, string audience = ClientId, string? issuer = null,
        string scope = "access_as_user", DateTime? expires = null, SecurityKey? key = null) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Audience = audience,
            Issuer = issuer ?? $"https://login.microsoftonline.com/{tenant}/v2.0",
            NotBefore = DateTime.UtcNow.AddHours(-2),
            IssuedAt = DateTime.UtcNow.AddHours(-2),
            Expires = expires ?? DateTime.UtcNow.AddHours(1),
            SigningCredentials = new(key ?? Key, SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object>
            {
                ["tid"] = tenant,
                ["oid"] = "oid-1",
                ["name"] = "Ada",
                ["preferred_username"] = "ada@example.com",
                ["scp"] = scope,
            },
        });
}
