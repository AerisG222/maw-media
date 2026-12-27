using System.Net;
using System.Net.Http.Json;
using MawMedia;
using MawMedia.Models;

namespace MawMedia.Services.Tests.Api;

// the http contract over a category's groups: the verbs, the scope, and how each
// refusal answers.  the rules are CategoryGroupAdminTests'; subjects come from
// RestrictionUniverse, signed in through its admin and friend.
public class CategoryGroupRoutesTests
    : ApiTestBase
{
    readonly TestFixture _fixture;

    public CategoryGroupRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    [Fact]
    public async Task PutReplacesTheGroupsAndAnswersWithThemAsStored()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        using var admin = Client(u.AdminExternalId, ApiScopes.MediaWrite);

        var put = await admin.PutAsJsonAsync(
            Groups(u.Category),
            new { groups = new[] { u.OutsiderGroup, u.AdminGroup, u.FriendGroup, u.AdminGroup } },
            JsonOptions,
            token);

        Assert.Equal(HttpStatusCode.OK, put.StatusCode);

        // read back as stored: deduplicated, in name order
        Guid[] expected = [u.AdminGroup, u.FriendGroup, u.OutsiderGroup];

        Assert.Equal(expected, await ReadGroups(put, token));
        Assert.Equal(expected, await ReadGroups(await admin.GetAsync(Groups(u.Category), token), token));
    }

    [Fact]
    public async Task PutWithProblemsListsThemAndChangesNothing()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        using var admin = Client(u.AdminExternalId, ApiScopes.MediaWrite);

        var response = await admin.PutAsJsonAsync(Groups(u.Category), new { groups = new[] { u.FriendGroup } }, JsonOptions, token);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var problems = await response.Content.ReadFromJsonAsync<CategoryGroupsProblem[]>(JsonOptions, token);

        Assert.NotNull(problems);
        Assert.Contains(problems, p => p.MediaId == u.AdminOnly.Id && p.Reason == "restriction_depends" && p.Detail == u.AdminGroupName);
        Assert.Contains(problems, p => p.Reason == "would_hide_from_you");
        Assert.Equal([u.AdminGroup, u.FriendGroup], await ReadGroups(await admin.GetAsync(Groups(u.Category), token), token));
    }

    [Fact]
    public async Task AMissingCategoryIsNotFound()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        using var admin = Client(u.AdminExternalId, ApiScopes.MediaWrite);

        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync(Groups(Guid.CreateVersion7()), token)).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await admin.PutAsJsonAsync(Groups(Guid.CreateVersion7()), new { groups = new[] { u.AdminGroup } }, JsonOptions, token)).StatusCode);
    }

    [Fact]
    public async Task ANonAdminIsForbidden()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        using var friend = Client(u.FriendExternalId, ApiScopes.MediaWrite);

        Assert.Equal(HttpStatusCode.Forbidden, (await friend.GetAsync(Groups(u.Category), token)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await friend.PutAsJsonAsync(Groups(u.Category), new { groups = new[] { u.FriendGroup } }, JsonOptions, token)).StatusCode);
    }

    [Fact]
    public async Task ChangingGroupsRequiresTheWriteScope()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        using var admin = Client(u.AdminExternalId, ApiScopes.MediaRead);

        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await admin.PutAsJsonAsync(Groups(u.Category), new { groups = new[] { u.AdminGroup } }, JsonOptions, token)).StatusCode);
    }

    static string Groups(Guid categoryId) => $"/api/v1/categories/{categoryId}/groups";

    static async Task<Guid[]> ReadGroups(HttpResponseMessage response, CancellationToken token)
    {
        var groups = await response.Content.ReadFromJsonAsync<Guid[]>(JsonOptions, token);

        Assert.NotNull(groups);

        return groups;
    }
}
