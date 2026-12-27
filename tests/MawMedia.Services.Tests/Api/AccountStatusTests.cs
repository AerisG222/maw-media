using System.Net.Http.Json;
using Dapper;
using MawMedia;
using MawMedia.Models;

namespace MawMedia.Services.Tests.Api;

// what a client is told about the person using it
public class AccountStatusTests
    : ApiTestBase
{
    readonly TestFixture _fixture;

    public AccountStatusTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task SaysWhatEachKindOfUserMayDo()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await Check(u.AdminExternalId, "active", true, Permissions.All);
        await Check(u.FriendExternalId, "active", false, []);
        await Check(Constants.EXTERNAL_ID_NOUSER, "inactive", false, []);
    }

    [Fact]
    public async Task ADisabledAdminIsInactiveAndMayDoNothing()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await using (var conn = _fixture.SetupDataSource.CreateConnection())
        {
            await conn.ExecuteAsync("UPDATE media.user SET disabled_at = NOW() WHERE id = @id;", new { id = u.Admin });
        }

        await Check(u.AdminExternalId, "inactive", false, []);
    }

    async Task Check(string sub, string status, bool isAdmin, IReadOnlyList<string> permissions)
    {
        using var client = Client(sub, ApiScopes.MediaRead);

        var answer = await client.GetFromJsonAsync<UserStatus>(
            "/api/v1/auth/account-status", JsonOptions, TestContext.Current.CancellationToken);

        Assert.NotNull(answer);
        Assert.Equal((status, isAdmin), (answer.Status, answer.IsAdmin));
        Assert.Equal(permissions, answer.Permissions);
    }
}
