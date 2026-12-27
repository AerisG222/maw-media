using System.Text.Json;
using Dapper;
using Microsoft.Extensions.Logging.Testing;

namespace MawMedia.Services.Tests;

// changes to who may see something leave a record - media.audit_event
public class AuditTests
{
    readonly TestFixture _fixture;

    public AuditTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task SharingACategoryIsRecordedOnceForEachRealChange()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        await Categories().SetCategoryGroups(u.Admin, u.Category, [u.AdminGroup, u.FriendGroup, u.OutsiderGroup], token);
        // the same again, and one that is refused
        await Categories().SetCategoryGroups(u.Admin, u.Category, [u.OutsiderGroup, u.AdminGroup, u.FriendGroup], token);
        await Categories().SetCategoryGroups(u.Friend, u.Category, [u.FriendGroup], token);

        var e = Assert.Single(await Events(u.Category));

        Assert.Equal((u.Admin, "category.set_groups", "category"), (e.User, e.Action, e.SubjectType));
        Assert.Equal([u.AdminGroupName, u.FriendGroupName], e.From);
        Assert.Equal([u.AdminGroupName, u.FriendGroupName, u.OutsiderGroupName], e.To);
    }

    [Fact]
    public async Task RestrictingAndUnrestrictingAPhotoAreRecorded()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        await Media().SetMediaGroups(u.Admin, [u.Spare.Id], [u.AdminGroup], token);
        await Media().SetMediaGroups(u.Admin, [u.Spare.Id], [u.AdminGroup], token);
        await Media().ClearMediaGroups(u.Admin, [u.Spare.Id, u.Open.Id], token);

        var events = await Events(u.Spare.Id);

        Assert.Equal(2, events.Count);
        Assert.All(events, e => Assert.Equal((u.Admin, "media.set_groups", "media"), (e.User, e.Action, e.SubjectType)));
        Assert.Empty(events[0].From);
        Assert.Equal([u.AdminGroupName], events[0].To);
        Assert.Equal([u.AdminGroupName], events[1].From);
        Assert.Empty(events[1].To);

        // it had no restriction to lift
        Assert.Empty(await Events(u.Open.Id));
    }

    sealed record Event(Guid User, string Action, string SubjectType, string[] From, string[] To);

    async Task<List<Event>> Events(Guid subject)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        var rows = await conn.QueryAsync<(Guid User, string Action, string SubjectType, string Detail)>(
            "SELECT user_id, action, subject_type, detail::TEXT FROM media.audit_event WHERE subject_id = @subject ORDER BY id;",
            new { subject });

        return rows
            .Select(r =>
            {
                using var detail = JsonDocument.Parse(r.Detail);

                return new Event(r.User, r.Action, r.SubjectType, Names(detail, "from"), Names(detail, "to"));
            })
            .ToList();
    }

    static string[] Names(JsonDocument detail, string property) =>
        [.. detail.RootElement.GetProperty(property).EnumerateArray().Select(g => g.GetProperty("name").GetString()!)];

    CategoryRepository Categories() =>
        new(new FakeLogger<CategoryRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache(), new AssetPathBuilder(), new FakeSearchRefresher());

    MediaRepository Media() =>
        new(new FakeLogger<MediaRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache(), new AssetPathBuilder());
}
