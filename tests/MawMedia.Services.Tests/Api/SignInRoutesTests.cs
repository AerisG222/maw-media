using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Dapper;
using MawMedia.Models;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace MawMedia.Services.Tests.Api;

// adding a sign-in over http: that starting takes having just signed in, and that what
// changes counts at once.  the rules themselves are SignInTests'
public class SignInRoutesTests
    : ApiTestBase
{
    const string APP = "the-web-app";

    static CancellationToken Token => TestContext.Current.CancellationToken;

    readonly TestFixture _fixture;

    public SignInRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task AddingAnotherSignInFromStartToFinish()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var second = await Stranger();

        using var friend = Client(u.FriendExternalId);
        using var them = Client(second);

        // so that their state is in the cache as it was
        Assert.Equal("inactive", await Status(them));

        var start = await Post(friend, "start", new { idToken = IdToken(u.FriendExternalId) });

        Assert.Equal(HttpStatusCode.OK, start.StatusCode);

        var body = new { token = await start.Content.ReadFromJsonAsync<string>(Token), kind = "code" };

        Assert.Equal($"{u.Tag} friend", await (await Post(them, "preview", body)).Content.ReadFromJsonAsync<string>(Token));
        Assert.Equal(HttpStatusCode.NoContent, (await Post(them, "complete", body)).StatusCode);
        Assert.Equal("active", await Status(them));
        Assert.Equal(HttpStatusCode.Gone, (await Post(them, "preview", body)).StatusCode);

        var signIns = await friend.GetFromJsonAsync<OwnSignIn[]>("/api/v1/auth/sign-ins", JsonOptions, Token);

        Assert.False(Assert.Single(signIns!, s => s.ExternalId == second).IsConfirmed);
        Assert.Equal(HttpStatusCode.Forbidden, (await Post(them, "remove", new { externalId = u.FriendExternalId })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(friend, "confirm", new { externalId = second })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Post(friend, "remove", new { externalId = second })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Post(friend, "remove", new { externalId = u.FriendExternalId })).StatusCode);
        Assert.NotEqual("active", await Status(them));
    }

    [Fact]
    public async Task SettingSomebodyUpAndLettingThemInWithALink()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        using var admin = Client(u.AdminExternalId, ApiScopes.UsersManage);
        using var them = Client(await Stranger());

        Assert.Equal("inactive", await Status(them));
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await admin.PostAsJsonAsync("/api/v1/access/users", new { name = "Gran", email = "gran" }, JsonOptions, Token)).StatusCode);

        var created = await admin.PostAsJsonAsync("/api/v1/access/users", new { name = "Gran", email = $"{u.Tag}@example.test" }, JsonOptions, Token);
        var id = await created.Content.ReadFromJsonAsync<Guid>(Token);
        var linked = await admin.PostAsync(new Uri($"/api/v1/access/users/{id}/sign-in-link", UriKind.Relative), null, Token);
        var link = await linked.Content.ReadFromJsonAsync<SignInLink>(JsonOptions, Token);

        Assert.Equal(HttpStatusCode.NoContent, (await Post(them, "complete", new { token = link!.Token, kind = "link" })).StatusCode);
        Assert.Equal("active", await Status(them));

        var signIn = Assert.Single((await them.GetFromJsonAsync<OwnSignIn[]>("/api/v1/auth/sign-ins", JsonOptions, Token))!);

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await admin.PostAsJsonAsync($"/api/v1/access/users/{id}/sign-ins/remove", new { externalId = signIn.ExternalId }, JsonOptions, Token)).StatusCode);
        Assert.NotEqual("active", await Status(them));
    }

    // anybody can sit down at a computer somebody left open, and its access token is renewed
    // without them
    [Theory]
    [InlineData("a while ago")]
    [InlineData("in the future")]
    [InlineData("without saying when")]
    [InlineData("somebody else")]
    [InlineData("another app")]
    [InlineData("another provider")]
    [InlineData("another key")]
    [InlineData("the app's own secret")]
    [InlineData("expired")]
    [InlineData("not a token")]
    [InlineData("nothing")]
    public async Task StartingTakesHavingJustSignedIn(string wrong)
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var sub = u.FriendExternalId;

        using var otherKey = RSA.Create(2048);
        using var friend = Client(sub);

        var idToken = wrong switch
        {
            "a while ago" => IdToken(sub, signedIn: TimeSpan.FromMinutes(-6)),
            "in the future" => IdToken(sub, signedIn: TimeSpan.FromMinutes(6)),
            "without saying when" => IdToken(sub, saysWhen: false),
            "somebody else" => IdToken(u.AdminExternalId),
            "another app" => IdToken(sub, app: "another"),
            "another provider" => IdToken(sub, issuer: "https://elsewhere.example.test/"),
            "another key" => IdToken(sub, key: new RsaSecurityKey(otherKey) { KeyId = "test" }),
            "the app's own secret" => IdToken(sub, key: new SymmetricSecurityKey(new byte[32]) { KeyId = "test" }),
            "expired" => IdToken(sub, expires: TimeSpan.FromMinutes(-2)),
            "not a token" => "x",
            _ => null
        };

        var response = await Post(friend, "start", new { idToken });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains("sign in again", await response.Content.ReadAsStringAsync(Token), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheAccessTokenHasToSayWhichAppItIsFor()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        using var friend = Client(u.FriendExternalId, ApiScopes.MediaRead);

        Assert.Equal(HttpStatusCode.Forbidden, (await Post(friend, "start", new { idToken = IdToken(u.FriendExternalId) })).StatusCode);
    }

    [Fact]
    public async Task NoneOfItIsForAnybodyNotSignedIn()
    {
        using var anonymous = Factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(new Uri("/api/v1/auth/sign-ins", UriKind.Relative), Token)).StatusCode);

        foreach (var path in new[] { "start", "confirm", "remove", "preview", "complete" })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await Post(anonymous, path, new { token = "x" })).StatusCode);
        }
    }

    HttpClient Client(string sub)
    {
        var client = Client(sub, ApiScopes.MediaRead);

        client.DefaultRequestHeaders.Add(TestAuthHandler.HEADER_APP, APP);

        return client;
    }

    static string IdToken(
        string sub,
        string app = APP,
        string issuer = ApiFactory.ISSUER,
        TimeSpan signedIn = default,
        bool saysWhen = true,
        TimeSpan? expires = null,
        SecurityKey? key = null)
    {
        var now = DateTimeOffset.UtcNow;
        var claims = new Dictionary<string, object> { ["sub"] = sub };

        key ??= ApiFactory.ProviderKey;

        if (saysWhen)
        {
            claims["auth_time"] = (now + signedIn).ToUnixTimeSeconds();
        }

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = app,
            Claims = claims,
            IssuedAt = now.UtcDateTime.AddHours(-1),
            NotBefore = now.UtcDateTime.AddHours(-1),
            Expires = (now + (expires ?? TimeSpan.FromHours(1))).UtcDateTime,
            SigningCredentials = new SigningCredentials(key, key is RsaSecurityKey ? SecurityAlgorithms.RsaSha256 : SecurityAlgorithms.HmacSha256)
        });
    }

    async Task<string> Stranger()
    {
        var externalId = $"google-oauth2|{Guid.CreateVersion7():N}";

        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(
            "INSERT INTO media.external_identity (external_id, created, modified, name, email, email_verified) VALUES (@externalId, NOW(), NOW(), 'Stranger', @externalId || '@example.test', TRUE);",
            new { externalId });

        return externalId;
    }

    static async Task<HttpResponseMessage> Post(HttpClient client, string path, object body) =>
        await client.PostAsJsonAsync($"/api/v1/auth/sign-ins/{path}", body, JsonOptions, Token);

    static async Task<string> Status(HttpClient client) =>
        (await client.GetFromJsonAsync<UserStatus>("/api/v1/auth/account-status", JsonOptions, Token))!.Status;
}
