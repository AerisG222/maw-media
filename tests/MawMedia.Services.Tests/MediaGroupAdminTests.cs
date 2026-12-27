using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging.Testing;

namespace MawMedia.Services.Tests;

// changing restrictions - media.set_media_groups and its neighbours - through the
// repository.  what a restriction *does* once set is MediaRestrictionTests' job;
// this file is about who may set one, what is refused, and that a refusal changes
// nothing.  every subject comes from RestrictionUniverse, for the reason it gives.
public class MediaGroupAdminTests
{
    const string BASE_URL = "https://example.test";

    readonly TestFixture _fixture;

    public MediaGroupAdminTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task AnAdminRestrictsAMediaAndTheRuleTakesEffect()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.NotNull(await Repo().GetMedia(u.Friend, BASE_URL, u.Spare.Id, token));

        var result = await Repo().SetMediaGroups(u.Admin, [u.Spare.Id], [u.AdminGroup], token);

        Assert.Equal(MediaRestrictionOutcome.Ok, result.Outcome);
        Assert.Null(await Repo().GetMedia(u.Friend, BASE_URL, u.Spare.Id, token));
        Assert.NotNull(await Repo().GetMedia(u.Admin, BASE_URL, u.Spare.Id, token));
        Assert.Equal([u.AdminGroup], (await Repo().GetMediaGroups(u.Admin, u.Spare.Id, token)).Groups);
    }

    [Fact]
    public async Task SettingARestrictionReplacesTheOneThere()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        await Repo().SetMediaGroups(u.Admin, [u.Spare.Id], [u.AdminGroup], token);
        await Repo().SetMediaGroups(u.Admin, [u.Spare.Id], [u.FriendGroup], token);

        // the whole list, not a delta: admin is gone, and the private admin - who
        // holds neither friend nor anything else this category grants - loses it
        Assert.Equal([u.FriendGroup], (await Repo().GetMediaGroups(u.Admin, u.Spare.Id, token)).Groups);
        Assert.NotNull(await Repo().GetMedia(u.Friend, BASE_URL, u.Spare.Id, token));
        Assert.Null(await Repo().GetMedia(u.Admin, BASE_URL, u.Spare.Id, token));
    }

    [Fact]
    public async Task EveryProblemIsReportedAndNothingChanges()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);
        var missing = Guid.CreateVersion7();
        var missingGroup = Guid.CreateVersion7();

        var result = await Repo().SetMediaGroups(
            u.Admin,
            [u.Spare.Id, u.Open.Id, u.Covered.Id, missing],
            [u.AdminGroup, missingGroup, u.OutsiderGroup],
            token);

        Assert.Equal(MediaRestrictionOutcome.Invalid, result.Outcome);

        var problems = result.Problems.Select(p => (p.MediaId, p.Reason, p.Detail)).ToList();

        Assert.Contains((null, "unknown_group", missingGroup.ToString()), problems);
        Assert.Contains((missing, "not_found", null), problems);
        // outsider is not granted the category, so it could never see these
        Assert.Contains((u.Spare.Id, "group_not_granted", u.OutsiderGroupName), problems);
        Assert.Contains((u.Open.Id, "group_not_granted", u.OutsiderGroupName), problems);
        // the teaser and the cover are each shown to a wider audience than the
        // restriction would allow
        Assert.Contains(problems, p => p.MediaId == u.Open.Id && p.Reason == "teaser");
        Assert.Contains(problems, p => p.MediaId == u.Covered.Id && p.Reason == "place_cover");

        // and Spare, which on its own would have passed the admin group, was not
        // restricted either: all or nothing
        Assert.Empty((await Repo().GetMediaGroups(u.Admin, u.Spare.Id, token)).Groups);
    }

    [Fact]
    public async Task AnEmptyGroupListIsRefusedRatherThanHidingTheMedia()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        var result = await Repo().SetMediaGroups(u.Admin, [u.Spare.Id], [], token);

        Assert.Equal(MediaRestrictionOutcome.Invalid, result.Outcome);
        Assert.Equal("no_groups", Assert.Single(result.Problems).Reason);
        Assert.NotNull(await Repo().GetMedia(u.Friend, BASE_URL, u.Spare.Id, token));
    }

    [Fact]
    public async Task ClearingLiftsTheRestriction()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Null(await Repo().GetMedia(u.Friend, BASE_URL, u.AdminOnly.Id, token));

        Assert.True(await Repo().ClearMediaGroups(u.Admin, [u.AdminOnly.Id], token));

        Assert.NotNull(await Repo().GetMedia(u.Friend, BASE_URL, u.AdminOnly.Id, token));
        Assert.Empty((await Repo().GetMediaGroups(u.Admin, u.AdminOnly.Id, token)).Groups);
    }

    [Fact]
    public async Task OnlyAnAdminMayReadOrChangeRestrictions()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Null(await Repo().GetGroups(u.Friend, token));
        Assert.Equal(MediaRestrictionOutcome.NotAllowed, (await Repo().GetMediaGroups(u.Friend, u.AdminOnly.Id, token)).Outcome);
        Assert.Equal(MediaRestrictionOutcome.NotAllowed, (await Repo().SetMediaGroups(u.Friend, [u.Spare.Id], [u.FriendGroup], token)).Outcome);
        Assert.False(await Repo().ClearMediaGroups(u.Friend, [u.AdminOnly.Id], token));

        // and none of it took effect
        Assert.Empty((await Repo().GetMediaGroups(u.Admin, u.Spare.Id, token)).Groups);
        Assert.Equal([u.AdminGroup], (await Repo().GetMediaGroups(u.Admin, u.AdminOnly.Id, token)).Groups);
    }

    [Fact]
    public async Task AnAdminCanListTheGroups()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        var groups = await Repo().GetGroups(u.Admin, token);

        Assert.NotNull(groups);
        Assert.Contains(new Group(Constants.GROUP_ADMIN, "admin", null), groups);
        Assert.Contains(new Group(u.AdminGroup, u.AdminGroupName, null), groups);
        Assert.Contains(new Group(u.FriendGroup, u.FriendGroupName, null), groups);
    }

    [Fact]
    public async Task AskingAboutAMissingMediaIsNotFound()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Equal(MediaRestrictionOutcome.NotFound, (await Repo().GetMediaGroups(u.Admin, Guid.CreateVersion7(), token)).Outcome);
    }

    [Fact]
    public async Task AnAdminCanFindAPhotoTheyHaveHiddenFromThemselves()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        // restricted to friend, which the admin does not hold - so it leaves every
        // listing the admin can make
        await Repo().SetMediaGroups(u.Admin, [u.Spare.Id], [u.FriendGroup], token);

        Assert.DoesNotContain(
            await Categories().GetCategoryMedia(u.Admin, BASE_URL, u.Category, token),
            m => m.Id == u.Spare.Id);

        var restricted = await Repo().GetRestrictedMedia(u.Admin, u.Category, token);

        Assert.NotNull(restricted);

        var spare = Assert.Single(restricted, r => r.MediaId == u.Spare.Id);

        Assert.False(spare.IsVisibleToYou);
        Assert.Equal([u.FriendGroup], spare.Groups);
        Assert.True(Assert.Single(restricted, r => r.MediaId == u.AdminOnly.Id).IsVisibleToYou);

        // and the restriction can then be lifted, which brings it back
        await Repo().ClearMediaGroups(u.Admin, [u.Spare.Id], token);

        Assert.Contains(
            await Categories().GetCategoryMedia(u.Admin, BASE_URL, u.Category, token),
            m => m.Id == u.Spare.Id);
    }

    [Fact]
    public async Task OnlyAnAdminCanListRestrictedMedia()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Null(await Repo().GetRestrictedMedia(u.Friend, u.Category, token));
        Assert.Null(await Repo().GetRestrictedMedia(u.Both, null, token));
    }

    MediaRepository Repo() =>
        new(new FakeLogger<MediaRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache(), new AssetPathBuilder());

    CategoryRepository Categories() =>
        new(new FakeLogger<CategoryRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache(), new AssetPathBuilder(), new FakeSearchRefresher());
}
