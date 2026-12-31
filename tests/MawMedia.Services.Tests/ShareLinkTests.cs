using Dapper;
using MawMedia.Services.Abstractions;
using NodaTime;
using Npgsql;

namespace MawMedia.Services.Tests;

// making view only links, changing them and turning them off: docs/content-management.md,
// section 4.9.  who may is also a row of WriteAccessTests.
//
// as the api's own account, in transactions that are rolled back.  RestrictionUniverse's
// Friend owns its category
public class ShareLinkTests
{
    readonly TestFixture _fixture;

    public ShareLinkTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task ItWorksUntilItIsTurnedOffAndThatIsFinal() => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u);

        Assert.Equal("working", await State(conn, link));

        // no end is no end
        await Setup(conn, "UPDATE media.share_link SET created = NOW() - INTERVAL '10 years' WHERE id = @link;", new { link });
        Assert.Equal("working", await State(conn, link));

        Assert.Equal(AccessOutcome.Applied, await Revoke(conn, u.Friend, link));
        Assert.Equal("off", await State(conn, link));

        Assert.Equal(AccessOutcome.NotFound, await Revoke(conn, u.Friend, link));
        Assert.Equal(AccessOutcome.NotFound, await Update(conn, u.Friend, link, "again", null));
        Assert.Equal("off", await State(conn, link));
    });

    [Fact]
    public async Task ItsEndCanBeMovedOrTakenAwayEvenOnceItHasPassed() => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u, InDays(1));

        Assert.Equal("working", await State(conn, link));

        await Setup(conn, "UPDATE media.share_link SET expires = NOW() WHERE id = @link;", new { link });
        Assert.Equal("ended", await State(conn, link));

        // its label alone, with the end as it was
        var ended = await conn.ExecuteScalarAsync<Instant>("SELECT expires FROM media.share_link WHERE id = @link;", new { link });

        Assert.Equal(AccessOutcome.Applied, await Update(conn, u.Friend, link, " the team ", ended));
        Assert.Equal("the team", await conn.ExecuteScalarAsync<string>("SELECT label FROM media.get_share_links(@user) WHERE id = @link;", new { user = u.Friend, link }));
        Assert.Equal("ended", await State(conn, link));

        Assert.Equal(AccessOutcome.EndsInThePast, await Update(conn, u.Friend, link, null, InDays(-1)));
        Assert.Equal(AccessOutcome.Applied, await Update(conn, u.Friend, link, null, InDays(1)));
        Assert.Equal("working", await State(conn, link));
        Assert.Equal(AccessOutcome.Applied, await Update(conn, u.Friend, link, null, null));
        Assert.Equal("working", await State(conn, link));

        Assert.Equal(AccessOutcome.EndsInThePast, (await TryMake(conn, u.Friend, u.Category, InDays(-1))).Outcome);
    });

    // it is the category's, so a new owner has it to look after and the last one does not
    [Fact]
    public async Task ItOutlastsWhoeverMadeIt() => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u);

        await Setup(
            conn,
            "UPDATE media.category SET owner_id = @both WHERE id = @category; UPDATE media.user SET disabled_at = NOW() WHERE id = @friend;",
            new { both = u.Both, category = u.Category, friend = u.Friend });

        Assert.Equal("working", await State(conn, link));
        Assert.Empty(await Links(conn, u.Friend));
        Assert.Equal(AccessOutcome.NotFound, await Revoke(conn, u.Friend, link));

        Assert.Equal([link], await Links(conn, u.Admin, u.Category));
        Assert.Equal([link], await Links(conn, u.Both));
        Assert.Equal(AccessOutcome.Applied, await Revoke(conn, u.Both, link));
    });

    [Fact]
    public async Task OnlyWhoeverMayShareTheCategoryHasAnythingToDoWithIt() => await Run(async (conn, u) =>
    {
        var first = await Make(conn, u);
        var second = await Make(conn, u);

        // Both sees the category, as a member of its groups
        foreach (var other in new[] { u.Both, u.Outsider, Guid.Empty })
        {
            Assert.Empty(await Links(conn, other));
            Assert.Empty(await Links(conn, other, u.Category));
            Assert.Equal(AccessOutcome.NotFound, (await TryMake(conn, other, u.Category, null)).Outcome);
            Assert.Equal(AccessOutcome.NotFound, await Update(conn, other, first, "mine", null));
            Assert.Equal(AccessOutcome.NotFound, await Revoke(conn, other, first));
        }

        // newest first.  in one transaction they are made at the same time
        await Setup(conn, "UPDATE media.share_link SET created = created - INTERVAL '1 minute' WHERE id = @first;", new { first });
        Assert.Equal([second, first], await Links(conn, u.Friend));
        Assert.Empty(await Links(conn, u.Friend, Guid.CreateVersion7()));

        // one is turned off without the other
        Assert.Equal(AccessOutcome.Applied, await Revoke(conn, u.Friend, first));
        Assert.Equal(("off", "working"), (await State(conn, first), await State(conn, second)));
    });

    [Fact]
    public async Task WhatWasDoneIsRecordedAndNothingWhenNothingChanged() => await Run(async (conn, u) =>
    {
        var link = await Make(conn, u);

        await Update(conn, u.Friend, link, "the team", null);
        await Update(conn, u.Friend, link, "the team", null);
        await Revoke(conn, u.Friend, link);

        Assert.Equal(
            ["category.create_link", "category.update_link", "category.revoke_link"],
            await conn.QueryAsync<string>("SELECT action FROM media.audit_event WHERE detail->>'linkId' = @link ORDER BY id;", new { link = link.ToString() }));
        Assert.False(await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.audit_event WHERE detail->>'linkId' = @link AND detail::TEXT ILIKE '%token%');", new { link = link.ToString() }));
    });

    // ------------------------------------------------------------------ helpers

    static Instant InDays(int days) => SystemClock.Instance.GetCurrentInstant() + Duration.FromDays(days);

    static async Task<(Guid Id, AccessOutcome Outcome)> TryMake(NpgsqlConnection conn, Guid user, Guid category, Instant? expires)
    {
        var id = Guid.CreateVersion7();

        return (id, await conn.ExecuteScalarAsync<AccessOutcome>(
            "SELECT media.create_share_link(@user, @id, @category, @token, @token, NULL, @expires);",
            new { user, id, category, token = id.ToByteArray(), expires }));
    }

    static async Task<Guid> Make(NpgsqlConnection conn, Universe u, Instant? expires = null)
    {
        var (id, outcome) = await TryMake(conn, u.Friend, u.Category, expires);

        Assert.Equal(AccessOutcome.Applied, outcome);

        return id;
    }

    static Task<AccessOutcome> Update(NpgsqlConnection conn, Guid user, Guid link, string? label, Instant? expires) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.update_share_link(@user, @link, @label, @expires);", new { user, link, label, expires });

    static Task<AccessOutcome> Revoke(NpgsqlConnection conn, Guid user, Guid link) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.revoke_share_link(@user, @link);", new { user, link });

    static Task<string?> State(NpgsqlConnection conn, Guid link) =>
        conn.ExecuteScalarAsync<string?>("SELECT media.get_share_link_state(@link);", new { link });

    static async Task<List<Guid>> Links(NpgsqlConnection conn, Guid user, Guid? category = null) =>
        (await conn.QueryAsync<Guid>("SELECT id FROM media.get_share_links(@user, @category);", new { user, category })).ToList();

    // what is not the api's to do
    static async Task Setup(NpgsqlConnection conn, string sql, object param)
    {
        await conn.ExecuteAsync("RESET ROLE;");
        await conn.ExecuteAsync(sql, param);
        await conn.ExecuteAsync("SET LOCAL ROLE svc_maw_media;");
    }

    async Task Run(Func<NpgsqlConnection, Universe, Task> run)
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);
        await using var tran = await conn.BeginTransactionAsync(token);

        await Setup(conn, "UPDATE media.category SET owner_id = @friend WHERE id = @category;", new { friend = u.Friend, category = u.Category });

        await run(conn, u);
    }
}
