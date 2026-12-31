using System.Security.Claims;
using MawMedia.Authorization.Claims;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;

namespace MawMedia.Services.Tests;

// who the caller is comes from the database, through the identity
// MediaIdentityClaimsTransformation adds - never from the access token.  the
// token's identity is first on the principal, so a claim of the same type inside
// it must not be what these read.
public class MediaIdentityTests
{
    const string CLAIM_USER_ID = "https://media.mikeandwan.us/claimTypes/userId";
    const string CLAIM_USER_STATUS = "https://media.mikeandwan.us/claimTypes/userStatus";
    const string CLAIM_IS_ADMIN = "https://media.mikeandwan.us/claimTypes/isAdmin";
    const string CLAIM_PERMISSION = "https://media.mikeandwan.us/claimTypes/permission";

    static ClaimsIdentity Token(Guid userId) =>
        new(
            [
                new Claim("sub", "someone"),
                new Claim(CLAIM_USER_ID, userId.ToString()),
                new Claim(CLAIM_USER_STATUS, "active"),
                new Claim(CLAIM_IS_ADMIN, "True"),
                new Claim(CLAIM_PERMISSION, Permissions.UserManage)
            ],
            authenticationType: "Bearer");

    [Fact]
    public void TheDatabaseIdentityWinsOverClaimsInTheToken()
    {
        var real = Guid.CreateVersion7();
        var principal = new ClaimsPrincipal([Token(Guid.CreateVersion7()), MediaIdentity.Create(real, "inactive", false, [])]);

        Assert.Equal(real, principal.GetMediaUserId());
        Assert.Equal("inactive", principal.GetUserStatus());
        Assert.False(principal.GetIsAdmin());
        Assert.Empty(principal.GetPermissions());
    }

    [Fact]
    public void ClaimsInTheTokenAloneAreNotAnIdentity()
    {
        // the transformation found no user, or never ran
        var principal = new ClaimsPrincipal(Token(Guid.CreateVersion7()));

        Assert.Null(principal.GetMediaUserId());
        Assert.Equal("inactive", principal.GetUserStatus());
        Assert.False(principal.GetIsAdmin());
        Assert.Empty(principal.GetPermissions());
    }

    [Fact]
    public void AnInactiveUserHasNoId()
    {
        var principal = new ClaimsPrincipal([Token(Guid.CreateVersion7()), MediaIdentity.Create(null, "inactive", false, [])]);

        Assert.Null(principal.GetMediaUserId());
    }

    // a program that works by its scope alone is nobody here, and the provider has nothing to say about
    // it either.  it asks for work every few seconds, and each would ask the provider in vain
    [Theory]
    [InlineData("abc@clients", "azp", "abc", false)]
    [InlineData("abc", "client_id", "abc", false)]
    // a person, with a token an app got for them
    [InlineData("google-oauth2|1", "azp", "abc", true)]
    [InlineData("google-oauth2|1", null, null, true)]
    public async Task OnlyPeopleAreLookedUpAtTheProvider(string sub, string? clientClaim, string? client, bool lookedUp)
    {
        var repo = new NobodyKnown();
        var claims = new List<Claim> { new("sub", sub) };

        if (clientClaim != null)
        {
            claims.Add(new Claim(clientClaim, client!));
        }

        var principal = await new MediaIdentityClaimsTransformation(new FakeLogger<MediaIdentityClaimsTransformation>(), repo)
            .TransformAsync(new ClaimsPrincipal(new ClaimsIdentity(claims, "Bearer")));

        Assert.Equal(lookedUp, repo.LookedUp);
        Assert.Null(principal.GetMediaUserId());
    }

    sealed class NobodyKnown
        : IAuthRepository
    {
        public bool LookedUp { get; private set; }

        public Task<IUserState> GetUserState(string externalId, CancellationToken token = default) => Task.FromResult<IUserState>(new NonExistentUser());

        public Task<IUserState> OnboardExternalIdentity(CancellationToken token = default)
        {
            LookedUp = true;

            return Task.FromResult<IUserState>(new NonExistentUser());
        }

        public Task<bool> GetIsAdmin(Guid userId, CancellationToken token = default) => throw new NotSupportedException();
        public Task<Instant?> GetAccessChanged(Guid userId, CancellationToken token = default) => throw new NotSupportedException();
    }
}
