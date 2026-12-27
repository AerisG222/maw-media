using Dapper;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Npgsql;

namespace MawMedia.Services.Tests;

// letting people in by invitation, and that one gives no more than it says:
// docs/content-management.md, section 4.3.
//
// as the api's own account, in transactions that are rolled back.  the sender is
// RestrictionUniverse's Friend, who can make categories, and so invite people
public class InvitationTests
{
    readonly TestFixture _fixture;

    public InvitationTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    // ------------------------------------------------------------------ what one does

    [Fact]
    public async Task ItLetsAStrangerIntoTheGroupAndNothingElse() => await Run(async (conn, u, group) =>
    {
        var invitation = await Invite(conn, u.Friend, group);
        var stranger = await Stranger(conn);

        Assert.Equal(AccessOutcome.Applied, await Accept(conn, stranger, invitation));

        var user = await UserOf(conn, stranger);

        Assert.NotNull(user);
        Assert.Equal([group], await conn.QueryAsync<Guid>("SELECT group_id FROM media.user_group WHERE user_id = @user;", new { user }));
        Assert.Empty(await conn.QueryAsync<string>("SELECT UNNEST(media.get_user_permissions(@user));", new { user }));
        Assert.Equal("accepted", await State(conn, u.Friend, invitation));

        // the sender knows them now, and so can add them to other groups
        Assert.Contains(user!.Value, await People(conn, u.Friend));

        // and whoever manages users can see who let them in
        Assert.Equal(u.Friend, await conn.ExecuteScalarAsync<Guid>("SELECT invited_by FROM media.get_inviters(@admin) WHERE user_id = @user;", new { admin = u.Admin, user }));
        Assert.Empty(await conn.QueryAsync<Guid>("SELECT user_id FROM media.get_inviters(@friend);", new { friend = u.Friend }));

        // they own nothing, so cannot pass it on
        Assert.Equal(AccessOutcome.NotAllowed, (await TryInvite(conn, user.Value, null)).Outcome);
        Assert.Equal(AccessOutcome.NotAllowed, (await TryInvite(conn, user.Value, group)).Outcome);
    });

    [Fact]
    public async Task WithoutAGroupTheyAreSomebodyToAddLater() => await Run(async (conn, u, group) =>
    {
        var stranger = await Stranger(conn);

        Assert.Equal(AccessOutcome.Applied, await Accept(conn, stranger, await Invite(conn, u.Friend, null)));

        var user = (await UserOf(conn, stranger))!.Value;

        Assert.Empty(await conn.QueryAsync<Guid>("SELECT category_id FROM media.user_category WHERE user_id = @user;", new { user }));
        Assert.Contains(user, await People(conn, u.Friend));
        Assert.DoesNotContain(user, await People(conn, u.Both));
        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.add_group_member(@friend, @group, @user);", new { friend = u.Friend, group, user }));
    });

    // no second user, and nobody is said to have let them in
    [Fact]
    public async Task SomebodyAlreadyHereJustJoins() => await Run(async (conn, u, group) =>
    {
        Assert.Equal(AccessOutcome.Applied, await Accept(conn, u.AdminExternalId, await Invite(conn, u.Friend, group)));

        Assert.Equal(u.Admin, await UserOf(conn, u.AdminExternalId));
        Assert.True(await IsIn(conn, u.Admin, group));
        Assert.True(await conn.ExecuteScalarAsync<bool>("SELECT access_changed IS NOT NULL FROM media.user WHERE id = @id;", new { id = u.Admin }));
        Assert.Empty(await conn.QueryAsync<Guid>("SELECT user_id FROM media.get_inviters(@admin) WHERE user_id = @admin;", new { admin = u.Admin }));
    });

    // ------------------------------------------------------------------ when it does not work

    [Fact]
    public async Task ItWorksOnce() => await Run(async (conn, u, group) =>
    {
        var invitation = await Invite(conn, u.Friend, group);

        Assert.Equal(AccessOutcome.Applied, await Accept(conn, await Stranger(conn), invitation));
        Assert.Equal(AccessOutcome.InvalidToken, await Accept(conn, await Stranger(conn), invitation));
        Assert.Equal(AccessOutcome.NotFound, await Revoke(conn, u.Friend, invitation));
    });

    // on connections of their own, and so not rolled back
    [Fact]
    public async Task OfManyArrivingTogetherOneGetsIn()
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);

        var invitation = await Invite(conn, u.Admin, u.FriendGroup);
        List<string> strangers = [];

        for (var i = 0; i < 6; i++)
        {
            strangers.Add(await Stranger(conn));
        }

        var outcomes = await Task.WhenAll(strangers.Select(async stranger =>
        {
            await using var own = await _fixture.DataSource.OpenConnectionAsync(token);

            return await Accept(own, stranger, invitation);
        }));

        Assert.Single(outcomes, AccessOutcome.Applied);
        Assert.Equal(5, outcomes.Count(o => o == AccessOutcome.InvalidToken));
    }

    [Theory]
    [InlineData("UPDATE media.invitation SET expires = NOW() WHERE id = @id;")]
    [InlineData("UPDATE media.user SET disabled_at = NOW() WHERE id = @friend;")]
    [InlineData("DELETE FROM media.user_role WHERE user_id = @friend;")]
    [InlineData("SELECT media.revoke_invitation(@friend, @id);")]
    [InlineData("SELECT media.revoke_invitation(@admin, @id);")]
    [InlineData("SELECT media.delete_own_group(@friend, @group);")]
    public async Task ItStopsWorking(string because) => await Run(async (conn, u, group) =>
    {
        var invitation = await Invite(conn, u.Friend, group);

        Assert.True(await IsOpen(conn, invitation));

        await Setup(conn, because, new { id = invitation.Id, friend = u.Friend, admin = u.Admin, group });

        var stranger = await Stranger(conn);

        Assert.False(await IsOpen(conn, invitation));
        Assert.Equal(AccessOutcome.InvalidToken, await Accept(conn, stranger, invitation));
        Assert.Null(await UserOf(conn, stranger));
    });

    [Fact]
    public async Task OneForAnAddressIsForThatAddressOnceVerified() => await Run(async (conn, u, group) =>
    {
        var invitation = await Invite(conn, u.Friend, group, " Gran@Example.test ");

        Assert.Equal(AccessOutcome.InvitationForSomebodyElse, await Accept(conn, await Stranger(conn), invitation));
        Assert.Equal(AccessOutcome.InvitationForSomebodyElse, await Accept(conn, await Stranger(conn, "gran@example.test", isVerified: false), invitation));
        Assert.Equal(AccessOutcome.Applied, await Accept(conn, await Stranger(conn, "gran@example.test"), invitation));
    });

    // it is never a way to become somebody who is here already
    [Fact]
    public async Task SomebodyElsesAddressDoesNotMakeThemThatUser() => await Run(async (conn, u, group) =>
    {
        var invitation = await Invite(conn, u.Friend, group);
        var stranger = await Stranger(conn, $"{u.Tag}-ADMIN@example.test");

        Assert.Equal(AccessOutcome.EmailInUse, await Accept(conn, stranger, invitation));
        Assert.Null(await UserOf(conn, stranger));

        // and is still good for whoever it was meant for
        Assert.True(await IsOpen(conn, invitation));
    });

    [Fact]
    public async Task ItDoesNotOverruleAnAdmin() => await Run(async (conn, u, group) =>
    {
        var invitation = await Invite(conn, u.Friend, group);
        var stranger = await Stranger(conn);

        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.reject_sign_in(@admin, @stranger);", new { admin = u.Admin, stranger }));
        Assert.Equal(AccessOutcome.SignInTaken, await Accept(conn, stranger, invitation));

        await Setup(conn, "UPDATE media.user SET disabled_at = NOW() WHERE id = @admin;", new { admin = u.Admin });
        Assert.Equal(AccessOutcome.UserDisabled, await Accept(conn, u.AdminExternalId, invitation));
        Assert.False(await IsIn(conn, u.Admin, group));
    });

    [Fact]
    public async Task ItIsNotForWhoeverSentIt() => await Run(async (conn, u, group) =>
        Assert.Equal(AccessOutcome.Self, await Accept(conn, u.FriendExternalId, await Invite(conn, u.Friend, group))));

    // ------------------------------------------------------------------ who may send one

    [Fact]
    public async Task OnlyToGroupsThatAreTheSendersToFill() => await Run(async (conn, u, group) =>
    {
        // a site group, and somebody else's
        Assert.Equal(AccessOutcome.NotFound, (await TryInvite(conn, u.Friend, u.FriendGroup)).Outcome);
        Assert.Equal(AccessOutcome.NotFound, (await TryInvite(conn, u.Admin, group)).Outcome);
        Assert.Equal(AccessOutcome.NotFound, (await TryInvite(conn, u.Friend, await conn.ExecuteScalarAsync<Guid>("SELECT media.ensure_personal_group(@friend);", new { friend = u.Friend }))).Outcome);

        Assert.Equal(AccessOutcome.NotAllowed, (await TryInvite(conn, u.Both, null)).Outcome);
        Assert.Equal(AccessOutcome.NotAllowed, (await TryInvite(conn, Guid.CreateVersion7(), null)).Outcome);

        // whoever manages users may fill a site group, but not the one that is shown everything
        Assert.Equal(AccessOutcome.Applied, (await TryInvite(conn, u.Admin, u.FriendGroup)).Outcome);
        Assert.Equal(AccessOutcome.NotFound, (await TryInvite(conn, u.Admin, Constants.GROUP_ADMIN)).Outcome);
    });

    [Fact]
    public async Task NoMoreThanTwentyWaitAtOnce() => await Run(async (conn, u, group) =>
    {
        var first = await Invite(conn, u.Friend, group);

        for (var i = 1; i < 20; i++)
        {
            await Invite(conn, u.Friend, group);
        }

        Assert.Equal(AccessOutcome.TooManyInvitations, (await TryInvite(conn, u.Friend, group)).Outcome);
        Assert.Equal(AccessOutcome.Applied, await Revoke(conn, u.Friend, first));
        Assert.Equal(AccessOutcome.Applied, (await TryInvite(conn, u.Friend, group)).Outcome);
    });

    [Fact]
    public async Task OnlyItsSenderOrAnAdminSeesOrRevokesOne() => await Run(async (conn, u, group) =>
    {
        var invitation = await Invite(conn, u.Friend, group);

        Assert.Equal(AccessOutcome.NotFound, await Revoke(conn, u.Both, invitation));
        Assert.Null(await State(conn, u.Both, invitation));
        Assert.Equal("waiting", await State(conn, u.Friend, invitation));
        Assert.Equal(AccessOutcome.Applied, await Revoke(conn, u.Admin, invitation));
        Assert.Equal("revoked", await State(conn, u.Friend, invitation));
    });

    // ------------------------------------------------------------------ helpers

    sealed record Sent(Guid Id, byte[] Hash);

    static async Task<(Sent Invitation, AccessOutcome Outcome)> TryInvite(NpgsqlConnection conn, Guid user, Guid? group, string? email = null)
    {
        var sent = new Sent(Guid.CreateVersion7(), Guid.CreateVersion7().ToByteArray());

        return (sent, await conn.ExecuteScalarAsync<AccessOutcome>(
            "SELECT media.create_invitation(@user, @id, @hash, @group, @email);",
            new { user, id = sent.Id, hash = sent.Hash, group, email }));
    }

    static async Task<Sent> Invite(NpgsqlConnection conn, Guid user, Guid? group, string? email = null)
    {
        var (sent, outcome) = await TryInvite(conn, user, group, email);

        Assert.Equal(AccessOutcome.Applied, outcome);

        return sent;
    }

    static Task<AccessOutcome> Accept(NpgsqlConnection conn, string externalId, Sent invitation) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.accept_invitation(@externalId, @hash, @id);", new { externalId, hash = invitation.Hash, id = Guid.CreateVersion7() });

    static Task<AccessOutcome> Revoke(NpgsqlConnection conn, Guid user, Sent invitation) =>
        conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.revoke_invitation(@user, @id);", new { user, id = invitation.Id });

    static Task<bool> IsOpen(NpgsqlConnection conn, Sent invitation) =>
        conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.get_open_invitation(@hash));", new { hash = invitation.Hash });

    static Task<string?> State(NpgsqlConnection conn, Guid user, Sent invitation) =>
        conn.ExecuteScalarAsync<string?>("SELECT state FROM media.get_invitations(@user) WHERE id = @id;", new { user, id = invitation.Id });

    static Task<Guid?> UserOf(NpgsqlConnection conn, string externalId) =>
        conn.ExecuteScalarAsync<Guid?>("SELECT user_id FROM media.external_identity WHERE external_id = @externalId;", new { externalId });

    static Task<bool> IsIn(NpgsqlConnection conn, Guid user, Guid group) =>
        conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM media.user_group WHERE user_id = @user AND group_id = @group);", new { user, group });

    static async Task<List<Guid>> People(NpgsqlConnection conn, Guid user) =>
        (await conn.QueryAsync<Guid>("SELECT id FROM media.get_people(@user);", new { user })).ToList();

    static async Task<string> Stranger(NpgsqlConnection conn, string? email = null, bool isVerified = true)
    {
        var externalId = $"google-oauth2|{Guid.CreateVersion7():N}";

        await conn.ExecuteAsync(
            "SELECT 1 FROM media.create_external_identity(@externalId, 'Stranger', @email, @isVerified, NULL, NULL, NULL);",
            new { externalId, email = email ?? $"{externalId}@example.test", isVerified });

        return externalId;
    }

    // what is not the api's to do
    static async Task Setup(NpgsqlConnection conn, string sql, object param)
    {
        await conn.ExecuteAsync("RESET ROLE;");
        await conn.ExecuteAsync(sql, param);
        await conn.ExecuteAsync("SET LOCAL ROLE svc_maw_media;");
    }

    async Task Run(Func<NpgsqlConnection, Universe, Guid, Task> run)
    {
        var token = TestContext.Current.CancellationToken;
        var u = await RestrictionUniverse.Create(_fixture);
        var group = Guid.CreateVersion7();

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(token);
        await using var tran = await conn.BeginTransactionAsync(token);

        await Setup(
            conn,
            """
            INSERT INTO media.role (id, name, description, created, created_by) VALUES (@role, 'test ' || @role, 'test', NOW(), @by);
            INSERT INTO media.role_permission (role_id, permission_code, created, created_by) VALUES (@role, @permission, NOW(), @by);
            INSERT INTO media.user_role (user_id, role_id, created, created_by) VALUES (@friend, @role, NOW(), @by);
            """,
            new { role = Guid.CreateVersion7(), permission = Permissions.CategoryCreate, friend = u.Friend, by = Constants.USER_ADMIN });

        Assert.Equal(AccessOutcome.Applied, await conn.ExecuteScalarAsync<AccessOutcome>("SELECT media.create_own_group(@friend, @group, 'hiking friends');", new { friend = u.Friend, group }));

        await run(conn, u, group);
    }
}
