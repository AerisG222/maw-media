using Dapper;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging.Testing;

namespace MawMedia.Services.Tests;

// managing who may see and do what, and above all that it can not be used to get more
// than one has: docs/content-management.md, section 3.6.
//
// subjects come from RestrictionUniverse.  Admin is an admin; Friend is made a manager,
// who holds user:manage and gps:edit and nothing else.
public class AccessTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    readonly TestFixture _fixture;

    public AccessTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task SomebodyWithoutThePermissionSeesNothingAndChangesNothing()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var pending = await SignIn();

        Assert.Empty(await Repo().GetUsers(u.Friend, Token));
        Assert.Empty(await Repo().GetPendingSignIns(u.Friend, Token));
        Assert.Empty(await Repo().GetGroups(u.Friend, Token));
        Assert.Empty(await Repo().GetRoles(u.Friend, Token));
        Assert.Empty(await Repo().GetPermissions(u.Friend, Token));
        Assert.Empty((await Repo().GetAuditEvents(u.Friend, null, 0, 10, Token)).Results);

        AccessOutcome[] outcomes =
        [
            (await Repo().ApproveSignIn(u.Friend, pending, [], [], Token)).Outcome,
            await Repo().AttachSignIn(u.Friend, pending, u.Both, Token),
            await Repo().RejectSignIn(u.Friend, pending, Token),
            await Repo().SetUserGroups(u.Friend, u.Both, [], Token),
            await Repo().SetUserRoles(u.Friend, u.Both, [], Token),
            await Repo().SetUserDisabled(u.Friend, u.Both, true, Token),
            (await Repo().CreateGroup(u.Friend, "x", Token)).Outcome,
            await Repo().UpdateGroup(u.Friend, u.OutsiderGroup, "x", Token),
            await Repo().DeleteGroup(u.Friend, u.OutsiderGroup, Token),
            (await Repo().CreateRole(u.Friend, "x", "", [], Token)).Outcome,
            await Repo().UpdateRole(u.Friend, await RoleId("contributor"), "x", "", [], Token),
            await Repo().DeleteRole(u.Friend, await RoleId("contributor"), Token)
        ];

        Assert.All(outcomes, o => Assert.Equal(AccessOutcome.NotAllowed, o));
    }

    [Fact]
    public async Task ApprovingMakesAUserWithTheirGroupsAndRoles()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var externalId = await SignIn();
        var contributor = await RoleId("contributor");

        Assert.Contains(await Repo().GetPendingSignIns(u.Admin, Token), p => p.ExternalId == externalId);

        var (id, outcome) = await Repo().ApproveSignIn(u.Admin, externalId, [u.FriendGroup], [contributor], Token);

        Assert.Equal(AccessOutcome.Applied, outcome);
        Assert.DoesNotContain(await Repo().GetPendingSignIns(u.Admin, Token), p => p.ExternalId == externalId);

        var user = await User(u.Admin, id);

        Assert.Equal([u.FriendGroup], user.GroupIds);
        Assert.Equal([contributor], user.RoleIds);
        Assert.Equal(externalId, Assert.Single(user.SignIns).ExternalId);
        Assert.Equal(id, Assert.IsType<ActivatedUser>(await Auth().GetUserState(externalId, Token)).UserId);
        Assert.Equal(["user.set_roles", "user.set_groups", "user.approve"], await Actions(u.Admin, id));

        // it is no longer waiting
        Assert.Equal(AccessOutcome.NotFound, (await Repo().ApproveSignIn(u.Admin, externalId, [], [], Token)).Outcome);
        Assert.Equal(AccessOutcome.NotFound, await Repo().RejectSignIn(u.Admin, externalId, Token));
        Assert.Equal(AccessOutcome.NotFound, await Repo().AttachSignIn(u.Admin, externalId, u.Friend, Token));
    }

    [Fact]
    public async Task ApprovingWithSomethingWrongMakesNobody()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var externalId = await SignIn();

        Assert.Equal(AccessOutcome.UnknownGroup, (await Repo().ApproveSignIn(u.Admin, externalId, [Guid.CreateVersion7()], [], Token)).Outcome);
        Assert.Equal(AccessOutcome.UnknownRole, (await Repo().ApproveSignIn(u.Admin, externalId, [], [Guid.CreateVersion7()], Token)).Outcome);
        Assert.Equal(AccessOutcome.AdminGroupFollowsRole, (await Repo().ApproveSignIn(u.Admin, externalId, [Constants.GROUP_ADMIN], [], Token)).Outcome);

        Assert.Contains(await Repo().GetPendingSignIns(u.Admin, Token), p => p.ExternalId == externalId);
        Assert.DoesNotContain(await Repo().GetUsers(u.Admin, Token), x => x.Email == Email(externalId));
    }

    // it may be the same person, or somebody who has their address now
    [Fact]
    public async Task AnAddressThatIsTakenIsAWarningAndAttachedOnlyWhenAsked()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var externalId = await SignIn($"{u.Tag}-FRIEND@example.test");

        var pending = Assert.Single(await Repo().GetPendingSignIns(u.Admin, Token), p => p.ExternalId == externalId);

        Assert.Equal(u.Friend, pending.EmailUserId);
        Assert.Equal(AccessOutcome.EmailInUse, (await Repo().ApproveSignIn(u.Admin, externalId, [], [], Token)).Outcome);
        Assert.Equal(AccessOutcome.Applied, await Repo().AttachSignIn(u.Admin, externalId, u.Friend, Token));
        Assert.Equal(u.Friend, Assert.IsType<ActivatedUser>(await Auth().GetUserState(externalId, Token)).UserId);
        Assert.Equal(2, (await User(u.Admin, u.Friend)).SignIns.Count);
    }

    [Fact]
    public async Task ARejectedSignInStaysOutUntilApproved()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var externalId = await SignIn();

        Assert.Equal(AccessOutcome.Applied, await Repo().RejectSignIn(u.Admin, externalId, Token));
        Assert.NotNull(Assert.Single(await Repo().GetPendingSignIns(u.Admin, Token), p => p.ExternalId == externalId).RejectedAt);
        Assert.IsType<NonActivatedUser>(await Auth().GetUserState(externalId, Token));

        Assert.Equal(AccessOutcome.Applied, (await Repo().ApproveSignIn(u.Admin, externalId, [], [], Token)).Outcome);
        Assert.IsType<ActivatedUser>(await Auth().GetUserState(externalId, Token));
    }

    [Fact]
    public async Task GroupsAreReplacedLeavingThoseSomebodyOwns()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var owned = Guid.CreateVersion7();

        await Setup(
            """
            INSERT INTO media.group (id, name, owner_id, created, created_by) VALUES (@owned, 'mine', @owner, NOW(), @owner);
            INSERT INTO media.user_group (user_id, group_id, created, created_by) VALUES (@friend, @owned, NOW(), @owner);
            """,
            new { owned, owner = u.Outsider, friend = u.Friend });

        Assert.Equal(AccessOutcome.Applied, await Repo().SetUserGroups(u.Admin, u.Friend, [u.OutsiderGroup], Token));
        Assert.Equal(new[] { u.OutsiderGroup, owned }.Order(), (await User(u.Admin, u.Friend)).GroupIds.Order());

        // theirs to give, not an admin's
        Assert.Equal(AccessOutcome.UnknownGroup, await Repo().SetUserGroups(u.Admin, u.Both, [owned], Token));

        // the same again is not a change
        Assert.Equal(AccessOutcome.Applied, await Repo().SetUserGroups(u.Admin, u.Friend, [u.OutsiderGroup], Token));
        Assert.Equal(["user.set_groups"], await Actions(u.Admin, u.Friend));
    }

    [Fact]
    public async Task TheAdminGroupComesAndGoesWithTheAdminRole()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var admin = await RoleId("admin");

        Assert.Equal(AccessOutcome.AdminGroupFollowsRole, await Repo().SetUserGroups(u.Admin, u.Friend, [Constants.GROUP_ADMIN], Token));

        Assert.Equal(AccessOutcome.Applied, await Repo().SetUserRoles(u.Admin, u.Friend, [admin], Token));
        Assert.Contains(Constants.GROUP_ADMIN, (await User(u.Admin, u.Friend)).GroupIds);

        Assert.Equal(AccessOutcome.AdminGroupFollowsRole, await Repo().SetUserGroups(u.Admin, u.Friend, [], Token));
        // sending it back is not a change
        Assert.Equal(AccessOutcome.Applied, await Repo().SetUserGroups(u.Admin, u.Friend, [Constants.GROUP_ADMIN], Token));

        Assert.Equal(AccessOutcome.Applied, await Repo().SetUserRoles(u.Admin, u.Friend, [], Token));
        Assert.Empty((await User(u.Admin, u.Friend)).GroupIds);
    }

    [Fact]
    public async Task NobodyChangesTheirOwnAccess()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Equal(AccessOutcome.Self, await Repo().SetUserGroups(u.Admin, u.Admin, [u.FriendGroup], Token));
        Assert.Equal(AccessOutcome.Self, await Repo().SetUserRoles(u.Admin, u.Admin, [], Token));
        Assert.Equal(AccessOutcome.Self, await Repo().SetUserDisabled(u.Admin, u.Admin, true, Token));
        Assert.Equal(AccessOutcome.Self, await Repo().AttachSignIn(u.Admin, await SignIn(), u.Admin, Token));
        Assert.False((await User(u.Admin, u.Admin)).CanManage);
    }

    // somebody trusted to let people in, and no further
    [Fact]
    public async Task AManagerCannotReachAnybodyWithMoreThanTheyHave()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var pending = await SignIn();

        await MakeManager(u);
        await Setup("INSERT INTO media.user_group (user_id, group_id, created, created_by) VALUES (@id, @group, NOW(), @id);", new { id = u.Both, group = Constants.GROUP_ADMIN });
        await GiveRole(u.Outsider, "contributor");

        // an admin, somebody who only sees everything, and somebody who may do something the
        // manager may not
        foreach (var target in new[] { u.Admin, u.Both, u.Outsider })
        {
            Assert.False((await User(u.Friend, target)).CanManage);
            // becoming them, which would be the way up
            Assert.Equal(AccessOutcome.Protected, await Repo().AttachSignIn(u.Friend, pending, target, Token));
            Assert.Equal(AccessOutcome.Protected, await Repo().SetUserGroups(u.Friend, target, [], Token));
            Assert.Equal(AccessOutcome.Protected, await Repo().SetUserRoles(u.Friend, target, [], Token));
            Assert.Equal(AccessOutcome.Protected, await Repo().SetUserDisabled(u.Friend, target, true, Token));
        }

        // disabled, they hold nothing - and must still be out of reach
        await Repo().SetUserRoles(u.Admin, u.Both, [await RoleId("admin")], Token);
        await Repo().SetUserDisabled(u.Admin, u.Both, true, Token);

        Assert.Equal(AccessOutcome.Protected, await Repo().SetUserDisabled(u.Friend, u.Both, false, Token));
    }

    [Fact]
    public async Task AManagerCannotGiveWhatTheyDoNotHave()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var pending = await SignIn();
        var manager = await MakeManager(u);
        var contributor = await RoleId("contributor");
        var admin = await RoleId("admin");

        var (id, outcome) = await Repo().ApproveSignIn(u.Friend, pending, [u.OutsiderGroup], [manager], Token);

        Assert.Equal(AccessOutcome.Applied, outcome);
        Assert.Equal(AccessOutcome.BeyondYourOwn, await Repo().SetUserRoles(u.Friend, id, [manager, contributor], Token));
        Assert.Equal(AccessOutcome.BeyondYourOwn, await Repo().SetUserRoles(u.Friend, id, [admin], Token));
        Assert.Equal(AccessOutcome.AdminGroupFollowsRole, await Repo().SetUserGroups(u.Friend, id, [Constants.GROUP_ADMIN], Token));
        Assert.Equal(AccessOutcome.BeyondYourOwn, (await Repo().ApproveSignIn(u.Friend, await SignIn(), [], [admin], Token)).Outcome);

        // nor by changing what a role they hold allows
        Assert.Equal(AccessOutcome.NotAllowed, await Repo().UpdateRole(u.Friend, manager, "x", "", [.. Permissions.All], Token));

        Assert.Equal(AccessOutcome.Applied, await Repo().SetUserRoles(u.Friend, id, [], Token));
    }

    // rolled back, as there is one per database
    [Fact]
    public async Task NobodyReachesThePrimaryAdmin()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await GiveRole(u.Both, "admin");

        await using var conn = await _fixture.SetupDataSource.OpenConnectionAsync(Token);
        await using var tran = await conn.BeginTransactionAsync(Token);

        await conn.ExecuteAsync("UPDATE media.user SET is_primary_admin = TRUE WHERE id = @id;", new { id = u.Both }, tran);

        foreach (var sql in new[]
        {
            "SELECT media.set_user_disabled(@admin, @target, TRUE);",
            "SELECT media.set_user_roles(@admin, @target, '{}');",
            "SELECT media.set_user_groups(@admin, @target, '{}');",
            "SELECT media.attach_sign_in(@admin, 'any', @target);"
        })
        {
            Assert.Equal((int)AccessOutcome.Protected, await conn.ExecuteScalarAsync<int>(sql, new { admin = u.Admin, target = u.Both }, tran));
        }
    }

    // each would otherwise pass the check before the other's change was there to see
    [Fact]
    public async Task TwoAdminsRemovingEachOtherLeaveOne()
    {
        for (var i = 0; i < 5; i++)
        {
            var u = await RestrictionUniverse.Create(_fixture);

            await GiveRole(u.Both, "admin");

            var outcomes = await Task.WhenAll(
                Repo().SetUserRoles(u.Admin, u.Both, [], Token),
                Repo().SetUserDisabled(u.Both, u.Admin, true, Token));

            Assert.Equal([AccessOutcome.Applied, AccessOutcome.NotAllowed], outcomes.Order());
        }
    }

    [Fact]
    public async Task ADisabledUserIsShutOutAndComesBackAsTheyWere()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var contributor = await RoleId("contributor");
        var pending = await SignIn();

        await Repo().SetUserRoles(u.Admin, u.Friend, [contributor], Token);

        Assert.Equal(AccessOutcome.Applied, await Repo().SetUserDisabled(u.Admin, u.Friend, true, Token));
        Assert.IsType<NonActivatedUser>(await Auth().GetUserState(u.FriendExternalId, Token));
        Assert.NotNull((await User(u.Admin, u.Friend)).DisabledAt);
        // another way in is not a way back in
        Assert.Equal(AccessOutcome.UserDisabled, await Repo().AttachSignIn(u.Admin, pending, u.Friend, Token));

        Assert.Equal(AccessOutcome.Applied, await Repo().SetUserDisabled(u.Admin, u.Friend, false, Token));

        var user = await User(u.Admin, u.Friend);

        Assert.Null(user.DisabledAt);
        Assert.Equal([u.FriendGroup], user.GroupIds);
        Assert.Equal([contributor], user.RoleIds);
    }

    [Fact]
    public async Task SiteGroupsAreMadeRenamedAndDeletedOnceUnused()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var (id, outcome) = await Repo().CreateGroup(u.Admin, $" {u.Tag} new ", Token);

        Assert.Equal(AccessOutcome.Applied, outcome);
        Assert.Equal(AccessOutcome.DuplicateName, (await Repo().CreateGroup(u.Admin, $"{u.Tag} NEW", Token)).Outcome);
        Assert.Equal(AccessOutcome.DuplicateName, await Repo().UpdateGroup(u.Admin, id, u.FriendGroupName, Token));
        Assert.Equal(AccessOutcome.Applied, await Repo().UpdateGroup(u.Admin, id, $"{u.Tag} renamed", Token));
        Assert.Equal($"{u.Tag} renamed", Assert.Single(await Repo().GetGroups(u.Admin, Token), g => g.Id == id).Name);

        // one shares a category, the other only restricts a photo
        Assert.Equal(AccessOutcome.InUse, await Repo().DeleteGroup(u.Admin, u.FriendGroup, Token));
        Assert.Equal(AccessOutcome.InUse, await Repo().DeleteGroup(u.Admin, u.OutsiderGroup, Token));

        Assert.Equal(AccessOutcome.Protected, await Repo().DeleteGroup(u.Admin, Constants.GROUP_ADMIN, Token));
        Assert.Equal(AccessOutcome.Protected, await Repo().UpdateGroup(u.Admin, Constants.GROUP_ADMIN, "x", Token));

        await Repo().SetUserGroups(u.Admin, u.Outsider, [id], Token);

        Assert.Equal(AccessOutcome.Applied, await Repo().DeleteGroup(u.Admin, id, Token));
        Assert.Empty((await User(u.Admin, u.Outsider)).GroupIds);
        Assert.Equal(["group.delete", "group.update", "group.create"], await Actions(u.Admin, id));
    }

    [Fact]
    public async Task RolesAreMadeChangedAndDeletedOnceUnheld()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var (id, outcome) = await Repo().CreateRole(u.Admin, $"{u.Tag} gps", "Fixes locations", [Permissions.GpsEdit], Token);

        Assert.Equal(AccessOutcome.Applied, outcome);
        Assert.Equal(AccessOutcome.UnknownPermission, (await Repo().CreateRole(u.Admin, $"{u.Tag} x", "", ["gps:edti"], Token)).Outcome);
        Assert.Equal(AccessOutcome.DuplicateName, (await Repo().CreateRole(u.Admin, $"{u.Tag} GPS", "", [], Token)).Outcome);

        await Repo().SetUserRoles(u.Admin, u.Friend, [id], Token);
        Assert.Equal([Permissions.GpsEdit], await Held(u.FriendExternalId));

        Assert.Equal(AccessOutcome.Applied, await Repo().UpdateRole(u.Admin, id, $"{u.Tag} places", "", [Permissions.PlaceEdit], Token));
        Assert.Equal([Permissions.PlaceEdit], await Held(u.FriendExternalId));

        Assert.Equal(AccessOutcome.InUse, await Repo().DeleteRole(u.Admin, id, Token));
        await Repo().SetUserRoles(u.Admin, u.Friend, [], Token);
        Assert.Equal(AccessOutcome.Applied, await Repo().DeleteRole(u.Admin, id, Token));

        var admin = Assert.Single(await Repo().GetRoles(u.Admin, Token), r => r.IsSystem);

        Assert.Equal(Permissions.All, admin.Permissions);
        Assert.Equal(AccessOutcome.Protected, await Repo().UpdateRole(u.Admin, admin.Id, "x", "", [], Token));
        Assert.Equal(AccessOutcome.Protected, await Repo().DeleteRole(u.Admin, admin.Id, Token));
        Assert.Equal(["role.delete", "role.update", "role.create"], await Actions(u.Admin, id));
    }

    // the rest names categories they may not know of
    [Fact]
    public async Task AManagerSeesOnlyWhatHappenedToPeople()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        await MakeManager(u);
        await Setup("INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail) VALUES (@admin, 'category.set_groups', 'category', @category, '{}');", new { admin = u.Admin, category = u.Category });
        await Repo().SetUserGroups(u.Admin, u.Outsider, [], Token);

        Assert.Single(await Actions(u.Admin, u.Category));
        Assert.Empty(await Actions(u.Friend, u.Category));
        Assert.Single(await Actions(u.Friend, u.Outsider));
        Assert.All((await Repo().GetAuditEvents(u.Friend, null, 0, 500, Token)).Results, e => Assert.Contains(e.SubjectType, new[] { "user", "sign_in" }));
    }

    async Task<Guid> MakeManager(Universe u)
    {
        var (id, outcome) = await Repo().CreateRole(u.Admin, $"{u.Tag} manager", "", [Permissions.UserManage, Permissions.GpsEdit], Token);

        Assert.Equal(AccessOutcome.Applied, outcome);
        Assert.Equal(AccessOutcome.Applied, await Repo().SetUserRoles(u.Admin, u.Friend, [id], Token));

        return id;
    }

    // somebody new, waiting
    async Task<string> SignIn(string? email = null)
    {
        var externalId = $"auth0|{Guid.CreateVersion7():N}";

        await Setup(
            "INSERT INTO media.external_identity (external_id, created, modified, name, email, email_verified) VALUES (@externalId, NOW(), NOW(), 'New Person', @email, TRUE);",
            new { externalId, email = email ?? Email(externalId) });

        return externalId;
    }

    static string Email(string externalId) => $"{externalId[6..]}@example.test";

    async Task<AccessUser> User(Guid caller, Guid id) => Assert.Single(await Repo().GetUsers(caller, Token), x => x.Id == id);

    async Task<IEnumerable<string>> Actions(Guid caller, Guid subject) =>
        (await Repo().GetAuditEvents(caller, subject, 0, 50, Token)).Results.Select(e => e.Action);

    async Task<IReadOnlyList<string>> Held(string externalId) =>
        Assert.IsType<ActivatedUser>(await Auth().GetUserState(externalId, Token)).Permissions;

    async Task<Guid> RoleId(string name)
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        return await conn.ExecuteScalarAsync<Guid>("SELECT id FROM media.role WHERE name = @name;", new { name });
    }

    async Task GiveRole(Guid user, string role) =>
        await Setup(
            "INSERT INTO media.user_role (user_id, role_id, created, created_by) SELECT @user, id, NOW(), @user FROM media.role WHERE name = @role;",
            new { user, role });

    async Task Setup(string sql, object param)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(sql, param);
    }

    AccessRepository Repo() =>
        new(new FakeLogger<AccessRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache());

    AuthRepository Auth() =>
        new(new FakeLogger<AuthRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache(), new FakeUserInfoClient(new UserInfo()));
}
