using Dapper;
using MawMedia.Models;
using Microsoft.Extensions.Logging.Testing;
using Npgsql;

namespace MawMedia.Services.Tests;

public class AuthRepositoryTests
{
    readonly TestFixture _fixture;

    public AuthRepositoryTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    public static TheoryData<string, Type, Guid?, bool> GetUserStateData => new()
    {
        { Guid.CreateVersion7().ToString(),  typeof(NonExistentUser), null, false },
        { Constants.EXTERNAL_ID_NOUSER, typeof(NonActivatedUser), null, false },
        { Constants.EXTERNAL_ID_USERADMIN, typeof(ActivatedUser), Constants.USER_ADMIN, true },
        { Constants.EXTERNAL_ID_JOHNDOE, typeof(ActivatedUser), Constants.USER_JOHNDOE, false }
    };

    [Theory]
    [MemberData(nameof(GetUserStateData))]
    public async Task GetUserStatus(string externalId, Type expectedType, Guid? userId, bool IsAdmin)
    {
        var repo = GetRepo();

        var state = await repo.GetUserState(externalId, TestContext.Current.CancellationToken);

        Assert.Equal(expectedType, state.GetType());

        if (state is NonActivatedUser nonactive)
        {
            Assert.Equal(externalId, nonactive.ExternalId);
        }

        if (state is ActivatedUser active)
        {
            Assert.Equal(externalId, active.ExternalId);
            Assert.Equal(userId, active.UserId);
            Assert.Equal(IsAdmin, active.IsAdmin);
        }
    }

    public static TheoryData<Guid, bool> GetIsAdminData => new()
    {
        { Guid.CreateVersion7(), false },
        { Constants.USER_ADMIN, true },
        { Constants.USER_JOHNDOE, false }
    };

    [Theory]
    [MemberData(nameof(GetIsAdminData))]
    public async Task IsAdmin(Guid userId, bool isAdmin)
    {
        var repo = GetRepo();

        var result = await repo.GetIsAdmin(userId, TestContext.Current.CancellationToken);

        Assert.Equal(isAdmin, result);
    }

    // holding an address says nothing about who somebody is.  not even for a user nobody has
    // signed in as yet: they are sent a link - see SignInTests
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Onboard_IsNeverMatchedByEmail(bool somebodyHasSignedIn)
    {
        var (userId, email) = await CreateUser();

        if (somebodyHasSignedIn)
        {
            await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);

            await conn.ExecuteAsync(
                "INSERT INTO media.external_identity (external_id, user_id, created, modified, name, email, email_verified) VALUES (@id, @userId, NOW(), NOW(), 'x', @email, TRUE);",
                new { id = NewExternalId(), userId, email });
        }

        Assert.IsType<NonActivatedUser>(await SignIn(email));
        Assert.IsType<NonActivatedUser>(await SignIn(email.ToUpperInvariant()));
    }

    [Fact]
    public async Task Onboard_AdminsEmail_DoesNotBecomeAdmin()
    {
        var state = await SignIn("admin@example.com");

        Assert.IsType<NonActivatedUser>(state);
    }

    [Fact]
    public async Task CreateUser_EmailAlreadyUsed_IsRefused()
    {
        var (_, email) = await CreateUser();

        var ex = await Assert.ThrowsAsync<PostgresException>(() => CreateUser(email.ToUpperInvariant()));

        Assert.Equal("uq_media_user$email", ex.ConstraintName);
    }

    static string NewExternalId() => $"test|{Guid.CreateVersion7()}";

    Task<IUserState> SignIn(string email, string? externalId = null, bool emailVerified = true) =>
        GetRepo(new UserInfo
        {
            Sub = externalId ?? NewExternalId(),
            Name = "Someone",
            Email = email,
            EmailVerified = emailVerified
        })
        .OnboardExternalIdentity(TestContext.Current.CancellationToken);

    async Task<(Guid UserId, string Email)> CreateUser(string? email = null)
    {
        var id = Guid.CreateVersion7();

        email ??= $"{id}@example.com";

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(TestContext.Current.CancellationToken);

        await conn.ExecuteAsync(
            """
            INSERT INTO media.user (id, created, modified, name, email)
            VALUES (@id, NOW(), NOW(), 'Set Up Ahead', @email);
            """,
            new { id, email }
        );

        return (id, email);
    }

    AuthRepository GetRepo(UserInfo? userInfo = null)
    {
        return new AuthRepository(
            new FakeLogger<AuthRepository>(),
            _fixture.DataSource.CreateConnection(),
            new FakeHybridCache(),
            new FakeUserInfoClient(userInfo)
        );
    }
}
