using Dapper;
using MawMedia.Models;
using MawMedia.Services.Abstractions;
using Microsoft.Extensions.Logging.Testing;

namespace MawMedia.Services.Tests;

// adding a way to sign in to a user, and above all that it can not be used to become
// somebody else: docs/content-management.md, section 3.10.
//
// Admin and Friend from RestrictionUniverse have one sign-in each, Both and Outsider none
public class SignInTests
{
    static CancellationToken Token => TestContext.Current.CancellationToken;

    readonly TestFixture _fixture;

    public SignInTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task SomebodySetUpAheadOfTimeGetsInWithTheirLinkOnce()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var email = $"{u.Tag}-new@example.test";
        var (id, outcome) = await Access().CreateUser(u.Admin, " Gran ", email, [u.FriendGroup], [], Token);

        Assert.Equal(AccessOutcome.Applied, outcome);

        var link = await Link(u.Admin, id);

        // a week, as they have not got anything yet
        Assert.InRange(link.Expires.ToDateTimeOffset(), DateTimeOffset.UtcNow.AddDays(6.9), DateTimeOffset.UtcNow.AddDays(7.1));
        Assert.Equal("Gran", await Repo().GetUserName(link.Token, SignInTokenKind.Link, Token));

        // whatever address they sign in with
        var gran = await Stranger();

        Assert.Equal(AccessOutcome.Applied, await Repo().UseToken(gran, link.Token, SignInTokenKind.Link, Token));
        Assert.Equal(id, await UserOf(gran));
        Assert.True(Assert.Single(await Repo().GetSignIns(gran, Token)).IsConfirmed);

        Assert.Null(await Repo().GetUserName(link.Token, SignInTokenKind.Link, Token));
        Assert.Equal(AccessOutcome.InvalidToken, await Repo().UseToken(await Stranger(), link.Token, SignInTokenKind.Link, Token));

        Assert.Equal(AccessOutcome.EmailInUse, (await Access().CreateUser(u.Admin, "Again", email.ToUpperInvariant(), [], [], Token)).Outcome);
    }

    [Fact]
    public async Task ALinkForSomebodyWhoHasSignedInLastsAnHour()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.InRange((await Link(u.Admin, u.Friend)).Expires.ToDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(59), DateTimeOffset.UtcNow.AddMinutes(61));

        // nor does it get longer for having none left
        Assert.Equal(AccessOutcome.Applied, await Access().RemoveSignIn(u.Admin, u.Friend, u.FriendExternalId, Token));
        Assert.InRange((await Link(u.Admin, u.Friend)).Expires.ToDateTimeOffset(), DateTimeOffset.UtcNow.AddMinutes(59), DateTimeOffset.UtcNow.AddMinutes(61));
    }

    [Fact]
    public async Task ALinkStopsWorking()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        // when there is a newer one
        var first = await Link(u.Admin, u.Both);
        var second = await Link(u.Admin, u.Both);

        await Refused(first);

        // when it is too old
        await Setup("UPDATE media.sign_in_token SET expires = NOW() - INTERVAL '1 second' WHERE user_id = @user;", new { user = u.Both });
        await Refused(second);

        // while the user is disabled
        var third = await Link(u.Admin, u.Both);

        Assert.Equal(AccessOutcome.Applied, await Access().SetUserDisabled(u.Admin, u.Both, true, Token));
        await Refused(third);
        Assert.Equal(AccessOutcome.UserDisabled, (await Access().CreateSignInLink(u.Admin, u.Both, Token)).Outcome);
        Assert.Equal(AccessOutcome.Applied, await Access().SetUserDisabled(u.Admin, u.Both, false, Token));

        // once they got in another way
        Assert.Equal(AccessOutcome.Applied, await Access().AttachSignIn(u.Admin, await Stranger(), u.Both, Token));
        await Refused(third);
    }

    [Fact]
    public async Task AManagerCannotLinkToSomebodyWithMoreThanTheyHave()
    {
        var u = await RestrictionUniverse.Create(_fixture);

        Assert.Equal(AccessOutcome.NotAllowed, (await Access().CreateSignInLink(u.Friend, u.Outsider, Token)).Outcome);
        Assert.Equal(AccessOutcome.NotAllowed, (await Access().CreateUser(u.Friend, "x", $"{u.Tag}-x@example.test", [], [], Token)).Outcome);
        Assert.Equal(AccessOutcome.NotAllowed, await Access().RemoveSignIn(u.Friend, u.Admin, u.AdminExternalId, Token));

        await MakeManager(u);

        Assert.Equal(AccessOutcome.Protected, (await Access().CreateSignInLink(u.Friend, u.Admin, Token)).Outcome);
        Assert.Equal(AccessOutcome.Protected, await Access().RemoveSignIn(u.Friend, u.Admin, u.AdminExternalId, Token));
        Assert.Equal(AccessOutcome.Self, (await Access().CreateSignInLink(u.Friend, u.Friend, Token)).Outcome);
        Assert.Equal(AccessOutcome.BeyondYourOwn, (await Access().CreateUser(u.Friend, "x", $"{u.Tag}-x@example.test", [], [await AdminRole()], Token)).Outcome);

        // nor keep a link until its user has been given more
        var kept = await Link(u.Friend, u.Outsider);

        Assert.Equal(AccessOutcome.Applied, await Access().SetUserRoles(u.Admin, u.Outsider, [await AdminRole()], Token));
        await Refused(kept);
    }

    [Fact]
    public async Task SomebodyAddsAnotherSignInAndConfirmsItWithTheFirst()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var second = await Stranger();

        Assert.Equal(AccessOutcome.Applied, await Repo().UseToken(second, await Code(u.FriendExternalId), SignInTokenKind.Code, Token));
        Assert.Equal(u.Friend, await UserOf(second));

        // until confirmed it signs in, and can do nothing to the others
        Assert.Equal(AccessOutcome.SignInUnconfirmed, await Repo().Confirm(second, second, Token));
        Assert.Equal(AccessOutcome.SignInUnconfirmed, await Repo().Remove(second, u.FriendExternalId, Token));
        Assert.Equal(AccessOutcome.SignInUnconfirmed, (await Repo().CreateCode(second, Token)).Outcome);

        var seen = Assert.Single(await Repo().GetSignIns(u.FriendExternalId, Token), s => !s.IsCurrent);

        Assert.Equal((second, false), (seen.ExternalId, seen.IsConfirmed));

        // whoever manages users is told as well
        Assert.Equal([(u.FriendExternalId, true), (second, false)], await Managed());
        Assert.Equal(AccessOutcome.Applied, await Repo().Confirm(u.FriendExternalId, second, Token));
        Assert.Equal([(u.FriendExternalId, true), (second, true)], await Managed());

        // which one, and how they said so, for whoever reads about it later
        var confirmed = (await Access().GetAuditEvents(u.Admin, u.Friend, 0, 10, Token)).Results.First(e => e.Action == "user.confirm_sign_in");

        Assert.Equal(second, confirmed.Detail.GetProperty("externalId").GetString());
        Assert.False(string.IsNullOrEmpty(confirmed.Detail.GetProperty("email").GetString()));
        Assert.Equal(u.FriendExternalId, confirmed.Detail.GetProperty("using").GetString());

        async Task<IEnumerable<(string, bool)>> Managed() =>
            (await Access().GetUsers(u.Admin, Token)).Single(x => x.Id == u.Friend).SignIns.Select(s => (s.ExternalId, s.IsConfirmed));

        // and now is as good as the first
        Assert.Equal(AccessOutcome.Applied, await Repo().Remove(second, u.FriendExternalId, Token));
        Assert.IsType<NonExistentUser>(await Auth().GetUserState(u.FriendExternalId, Token));
        Assert.Equal(AccessOutcome.LastSignIn, await Repo().Remove(second, second, Token));
    }

    [Fact]
    public async Task ACodeIsNotALinkNorALinkACode()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var code = await Code(u.FriendExternalId);
        var link = (await Link(u.Admin, u.Both)).Token;
        var stranger = await Stranger();

        Assert.Null(await Repo().GetUserName(code, SignInTokenKind.Link, Token));
        Assert.Null(await Repo().GetUserName(link, SignInTokenKind.Code, Token));
        Assert.Equal(AccessOutcome.InvalidToken, await Repo().UseToken(stranger, code, SignInTokenKind.Link, Token));
        Assert.Equal(AccessOutcome.InvalidToken, await Repo().UseToken(stranger, link, SignInTokenKind.Code, Token));
    }

    [Fact]
    public async Task ASignInThatBelongsToSomebodyIsNeverMoved()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var code = await Code(u.FriendExternalId);

        Assert.Equal(AccessOutcome.SignInTaken, await Repo().UseToken(u.AdminExternalId, code, SignInTokenKind.Code, Token));
        Assert.Equal(AccessOutcome.SignInTaken, await Repo().UseToken(u.FriendExternalId, code, SignInTokenKind.Code, Token));
        Assert.Equal(AccessOutcome.SignInTaken, await Repo().UseToken(u.FriendExternalId, (await Link(u.Admin, u.Both)).Token, SignInTokenKind.Link, Token));
        Assert.Equal(u.Admin, await UserOf(u.AdminExternalId));

        // which did not use it up
        Assert.Equal(AccessOutcome.Applied, await Repo().UseToken(await Stranger(), code, SignInTokenKind.Code, Token));
    }

    // somebody turned away has to be let in by somebody who may
    [Fact]
    public async Task ASignInThatWasTurnedAwayNeedsALink()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var rejected = await Stranger();

        Assert.Equal(AccessOutcome.Applied, await Access().RejectSignIn(u.Admin, rejected, Token));
        Assert.Equal(AccessOutcome.SignInTaken, await Repo().UseToken(rejected, await Code(u.FriendExternalId), SignInTokenKind.Code, Token));
        Assert.Equal(AccessOutcome.Applied, await Repo().UseToken(rejected, (await Link(u.Admin, u.Both)).Token, SignInTokenKind.Link, Token));
        Assert.Equal(u.Both, await UserOf(rejected));
    }

    [Fact]
    public async Task NobodyWhoIsNotInCanMakeACodeOrSeeAnything()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var stranger = await Stranger();

        Assert.Equal(AccessOutcome.Applied, await Access().SetUserDisabled(u.Admin, u.Friend, true, Token));

        foreach (var externalId in new[] { stranger, u.FriendExternalId, "nobody" })
        {
            Assert.Empty(await Repo().GetSignIns(externalId, Token));
            Assert.Equal(AccessOutcome.NotAllowed, (await Repo().CreateCode(externalId, Token)).Outcome);
            Assert.Equal(AccessOutcome.NotAllowed, await Repo().Confirm(externalId, u.AdminExternalId, Token));
            Assert.Equal(AccessOutcome.NotAllowed, await Repo().Remove(externalId, u.AdminExternalId, Token));
        }

        // nor do anything to somebody else's
        Assert.Equal(AccessOutcome.NotFound, await Repo().Confirm(u.AdminExternalId, u.FriendExternalId, Token));
        Assert.Equal(AccessOutcome.Applied, await Access().AttachSignIn(u.Admin, stranger, u.Both, Token));
        Assert.Equal(AccessOutcome.NotFound, await Access().RemoveSignIn(u.Admin, u.Both, u.FriendExternalId, Token));
    }

    // they can not get back in with a code they made while they were
    [Fact]
    public async Task RemovingASignInEndsTheCodesMadeWithIt()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var code = await Code(u.FriendExternalId);

        Assert.Equal(AccessOutcome.Applied, await Access().RemoveSignIn(u.Admin, u.Friend, u.FriendExternalId, Token));
        Assert.Equal(AccessOutcome.InvalidToken, await Repo().UseToken(await Stranger(), code, SignInTokenKind.Code, Token));
    }

    // how somebody who lost the account they signed in with is helped
    [Fact]
    public async Task WhatIsLeftWhenAnAdminRemovesTheOldOneIsTheirs()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var found = await Stranger();

        Assert.Equal(AccessOutcome.Applied, await Repo().UseToken(found, (await Link(u.Admin, u.Friend)).Token, SignInTokenKind.Link, Token));
        Assert.False(Assert.Single(await Repo().GetSignIns(found, Token), s => s.IsCurrent).IsConfirmed);
        Assert.Equal(AccessOutcome.Applied, await Access().RemoveSignIn(u.Admin, u.Friend, u.FriendExternalId, Token));
        Assert.True(Assert.Single(await Repo().GetSignIns(found, Token)).IsConfirmed);
    }

    [Fact]
    public async Task OfSeveralUsingOneAtOnceOnlyOneGetsIn()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var code = await Code(u.FriendExternalId);
        var strangers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Stranger()));

        var outcomes = await Task.WhenAll(strangers.Select(s => Repo().UseToken(s, code, SignInTokenKind.Code, Token)));

        Assert.Single(outcomes, AccessOutcome.Applied);
        Assert.Equal(5, outcomes.Count(o => o == AccessOutcome.InvalidToken));
    }

    [Fact]
    public async Task TwoRemovingEachOtherLeaveOne()
    {
        for (var i = 0; i < 5; i++)
        {
            var u = await RestrictionUniverse.Create(_fixture);
            var second = await Stranger();

            Assert.Equal(AccessOutcome.Applied, await Repo().UseToken(second, await Code(u.FriendExternalId), SignInTokenKind.Code, Token));
            Assert.Equal(AccessOutcome.Applied, await Repo().Confirm(u.FriendExternalId, second, Token));

            var outcomes = await Task.WhenAll(
                Repo().Remove(second, u.FriendExternalId, Token),
                Repo().Remove(u.FriendExternalId, second, Token));

            Assert.Single(outcomes, AccessOutcome.Applied);
        }
    }

    async Task Refused(SignInLink link)
    {
        Assert.Null(await Repo().GetUserName(link.Token, SignInTokenKind.Link, Token));
        Assert.Equal(AccessOutcome.InvalidToken, await Repo().UseToken(await Stranger(), link.Token, SignInTokenKind.Link, Token));
    }

    async Task<SignInLink> Link(Guid caller, Guid user)
    {
        var (link, outcome) = await Access().CreateSignInLink(caller, user, Token);

        Assert.Equal(AccessOutcome.Applied, outcome);

        return link!;
    }

    async Task<string> Code(string externalId)
    {
        var (code, outcome) = await Repo().CreateCode(externalId, Token);

        Assert.Equal(AccessOutcome.Applied, outcome);

        return code!;
    }

    async Task<string> Stranger()
    {
        var externalId = $"google-oauth2|{Guid.CreateVersion7():N}";

        await Setup(
            "INSERT INTO media.external_identity (external_id, created, modified, name, email, email_verified) VALUES (@externalId, NOW(), NOW(), 'Stranger', @externalId || '@example.test', TRUE);",
            new { externalId });

        return externalId;
    }

    async Task<Guid> UserOf(string externalId) =>
        Assert.IsType<ActivatedUser>(await Auth().GetUserState(externalId, Token)).UserId;

    async Task MakeManager(Universe u)
    {
        var (id, _) = await Access().CreateRole(u.Admin, $"{u.Tag} manager", "", [Permissions.UserManage], Token);

        Assert.Equal(AccessOutcome.Applied, await Access().SetUserRoles(u.Admin, u.Friend, [id], Token));
    }

    async Task<Guid> AdminRole()
    {
        await using var conn = _fixture.DataSource.CreateConnection();

        return await conn.ExecuteScalarAsync<Guid>("SELECT id FROM media.role WHERE is_system;");
    }

    async Task Setup(string sql, object param)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(sql, param);
    }

    SignInRepository Repo() =>
        new(new FakeLogger<SignInRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache());

    AccessRepository Access() =>
        new(new FakeLogger<AccessRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache());

    AuthRepository Auth() =>
        new(new FakeLogger<AuthRepository>(), _fixture.DataSource.CreateConnection(), new FakeHybridCache(), new FakeUserInfoClient(new UserInfo()));
}
