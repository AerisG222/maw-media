using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using MawMedia.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace MawMedia.Services.Tests.Api;

// what somebody with a view only link sees, over http and against what is in the database.  these
// routes ask for no sign-in, so the tests that matter most are of what they must not tell.
//
// RestrictionUniverse's Friend owns its category
public class SharedRoutesTests
    : ApiTestBase
{
    const string ROUTE = "/api/v1/shared";

    static CancellationToken Token => TestContext.Current.CancellationToken;

    readonly TestFixture _fixture;

    public SharedRoutesTests(TestFixture fixture)
        : base(fixture)
    {
        _fixture = fixture;
    }

    // every name in the answer, so that one more has to be thought about here
    [Fact]
    public async Task ItShowsANameADateAndThePhotosAndNothingElse()
    {
        var s = await Setup();
        var cookie = await OpenCookie(s);

        using var response = await SendWithCookie(HttpMethod.Get, Uri(s.Link), cookie);
        var body = await response.Content.ReadAsStringAsync(Token);
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["canJoin", "effectiveDate", "media", "name"], Names(root));
        Assert.Equal($"{s.U.Tag} restricted", root.GetProperty("name").GetString());
        Assert.Equal("2001-01-01", root.GetProperty("effectiveDate").GetString());

        foreach (var media in root.GetProperty("media").EnumerateArray())
        {
            Assert.Equal(["files", "id", "type"], Names(media));

            foreach (var file in media.GetProperty("files").EnumerateArray())
            {
                Assert.Equal(["id", "path", "scale", "type"], Names(file));
            }
        }

        // where a file is kept, and what it is called there
        Assert.DoesNotContain("/assets", body, StringComparison.Ordinal);
        Assert.DoesNotContain(".avif", body, StringComparison.Ordinal);
    }

    // of the five in the category two are restricted, one of them to a group the category is
    // shared with.  one more waits for approval, and one that is shown also has its original
    [Fact]
    public async Task ItLeavesOutWhatIsRestrictedWaitingOrOriginal()
    {
        var s = await Setup();
        var cookie = await OpenCookie(s);
        var shown = (await Category(s, cookie)).Media;

        Assert.Equal(
            new[] { s.U.Open.Id, s.U.Spare.Id, s.U.Covered.Id }.Order(),
            shown.Select(m => m.Id).Order());

        Assert.All(shown, m => Assert.Equal("qvg-fill", Assert.Single(m.Files).Scale));

        // nor by asking for the file itself, which it does for each it does show
        foreach (var file in shown.SelectMany(m => m.Files))
        {
            Assert.Equal(HttpStatusCode.OK, await Status(file.Path, cookie));
        }

        foreach (var hidden in new[] { s.Original, s.WaitingFile, s.ElsewhereFile, await FileOf(s.U.AdminOnly.Id), await FileOf(s.U.OutsiderOnly.Id), Guid.CreateVersion7() })
        {
            Assert.Equal(HttpStatusCode.NotFound, await Status(FilePath(s.Link, hidden), cookie));
        }
    }

    [Fact]
    public async Task ChangesShowAtOnce()
    {
        var s = await Setup();
        var cookie = await OpenCookie(s);
        var spare = FilePath(s.Link, await FileOf(s.U.Spare.Id));

        Assert.Equal(HttpStatusCode.OK, await Status(spare, cookie));

        await Sql("INSERT INTO media.media_group (media_id, group_id, created, created_by) VALUES (@media, @group, NOW(), @user);",
            new { media = s.U.Spare.Id, group = s.U.FriendGroup, user = s.U.Friend });

        Assert.Equal(HttpStatusCode.NotFound, await Status(spare, cookie));
        Assert.Equal(2, (await Category(s, cookie)).Media.Count);

        // without any photos it is still a category
        await Sql("DELETE FROM media.category_media WHERE category_id = @category;", new { category = s.U.Category });

        var empty = await Category(s, cookie);

        Assert.Equal($"{s.U.Tag} restricted", empty.Name);
        Assert.Empty(empty.Media);
    }

    [Theory]
    [InlineData("UPDATE media.share_link SET revoked_at = NOW() WHERE id = @link;")]
    [InlineData("UPDATE media.share_link SET expires = NOW() WHERE id = @link;")]
    public async Task OnceItStopsWorkingSoDoesTheCookie(string stop)
    {
        var s = await Setup();
        var cookie = await OpenCookie(s);
        var file = FilePath(s.Link, await FileOf(s.U.Open.Id));

        Assert.Equal(HttpStatusCode.OK, await Status(file, cookie));

        await Sql(stop, new { link = s.Link });

        Assert.Equal(HttpStatusCode.NotFound, await Status(file, cookie));
        Assert.Equal(HttpStatusCode.NotFound, await Status($"{ROUTE}/{s.Link}", cookie));

        using var again = await Open(s.LinkToken);

        Assert.Equal(HttpStatusCode.NotFound, again.StatusCode);
        Assert.False(again.Headers.Contains("Set-Cookie"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("nothing-like-one")]
    [InlineData(null)]
    public async Task OtherTokensOpenNothing(string? linkToken)
    {
        using var response = await Open(linkToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var longer = await Open(new string('x', 5000));

        Assert.Equal(HttpStatusCode.NotFound, longer.StatusCode);
    }

    [Fact]
    public async Task TheCookieIsLockedDownAndEndsWithTheLink()
    {
        var s = await Setup();

        using var response = await Open(s.LinkToken);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));

        Assert.StartsWith("__Secure-", cookie, StringComparison.Ordinal);
        Assert.Contains($"path={ROUTE}/{s.Link};", cookie, StringComparison.Ordinal);
        Assert.Contains("secure", cookie[10..], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain=", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.InRange((await Session(response)).ExpiresInSeconds, 3590, 3600);

        await Sql("UPDATE media.share_link SET expires = NOW() + INTERVAL '5 minutes' WHERE id = @link;", new { link = s.Link });

        using var ending = await Open(s.LinkToken);

        Assert.InRange((await Session(ending)).ExpiresInSeconds, 1, 300);
    }

    [Fact]
    public async Task OnlyItsOwnCookieOpensIt()
    {
        var s = await Setup();
        var other = await Setup();
        var cookie = await OpenCookie(s);
        var file = FilePath(s.Link, await FileOf(s.U.Open.Id));

        foreach (var path in new[] { $"{ROUTE}/{s.Link}", file })
        {
            Assert.Equal(HttpStatusCode.OK, await Status(path, cookie));
            Assert.Equal(HttpStatusCode.Unauthorized, await Status(path, await OpenCookie(other)));
            Assert.Equal(HttpStatusCode.Unauthorized, await Status(path, cookie + "x"));
            Assert.Equal(HttpStatusCode.Unauthorized, await Status(path, "__Secure-maw-media-shared=" + s.Link));

            // nor being signed in, even as whoever made it
            Assert.Equal(HttpStatusCode.Unauthorized, await Status(path, await AssetCookie(s.U.FriendExternalId, ApiScopes.MediaRead)));

            using var owner = Client(s.U.FriendExternalId, ApiScopes.MediaRead);
            using var response = await owner.GetAsync(new Uri(path, UriKind.RelativeOrAbsolute), Token);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        // and a file of one link is not to be had through another
        Assert.Equal(HttpStatusCode.NotFound, await Status(FilePath(other.Link, await FileOf(s.U.Open.Id)), await OpenCookie(other)));
    }

    // every route there is, so a new one is covered the day it is added
    [Fact]
    public async Task TheCookieIsNoUseAnywhereElse()
    {
        var s = await Setup();
        var cookie = await OpenCookie(s);
        var asked = 0;

        foreach (var endpoint in Endpoints())
        {
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() != null)
            {
                continue;
            }

            foreach (var method in endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods)
            {
                using var response = await SendWithCookie(new HttpMethod(method), new Uri(Fill(endpoint), UriKind.Relative), cookie);

                Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{method} {Fill(endpoint)} answered {response.StatusCode}");
                asked++;
            }
        }

        Assert.True(asked > 100, $"only {asked} routes were asked");

        Assert.Equal(HttpStatusCode.Unauthorized, await Status(s.U.Open.Path, cookie));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status($"/assets/faces/{s.U.OpenFace}.avif", cookie));
        Assert.Equal(HttpStatusCode.Unauthorized, await Status($"/assets/covers/{s.U.Place}.avif", cookie));
    }

    [Fact]
    public void NothingElseCanBeReachedWithoutSigningIn() =>
        Assert.Equal(
            ["auth-delete-asset-session", "invitation-preview", "shared-category", "shared-file", "shared-open"],
            Endpoints()
                .Where(e => e.Metadata.GetMetadata<IAllowAnonymous>() != null)
                .Select(e => e.Metadata.GetMetadata<IEndpointNameMetadata>()?.EndpointName ?? e.RoutePattern.RawText)
                .Order(StringComparer.Ordinal));

    [Fact]
    public async Task FilesComeInPartsAndAreKeptByNobodyButTheBrowser()
    {
        var s = await Setup();
        var cookie = await OpenCookie(s);
        var path = FilePath(s.Link, await FileOf(s.U.Open.Id));

        using var whole = await SendWithCookie(HttpMethod.Get, new Uri(path, UriKind.Relative), cookie);

        Assert.Equal("image/avif", whole.Content.Headers.ContentType!.MediaType);
        Assert.Equal(ApiFactory.StubRendition(s.U.Open.Path), await whole.Content.ReadAsByteArrayAsync(Token));
        Assert.True(whole.Headers.CacheControl!.Private);
        Assert.InRange(whole.Headers.CacheControl.MaxAge!.Value, TimeSpan.FromSeconds(1), TimeSpan.FromHours(1));
        Assert.Contains("Origin", whole.Headers.Vary);

        using var client = Factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, path);

        request.Headers.Add("Cookie", cookie);
        request.Headers.Range = new RangeHeaderValue(4, 7);

        using var part = await client.SendAsync(request, Token);

        Assert.Equal(HttpStatusCode.PartialContent, part.StatusCode);
        Assert.Equal("ftyp"u8.ToArray(), await part.Content.ReadAsByteArrayAsync(Token));
    }

    [Fact]
    public async Task SearchEnginesAreToldToKeepOutWhateverTheAnswer()
    {
        var s = await Setup();
        var cookie = await OpenCookie(s);

        using var opened = await Open(s.LinkToken);
        using var refused = await Open("nothing-like-one");
        using var category = await SendWithCookie(HttpMethod.Get, Uri(s.Link), cookie);
        using var file = await SendWithCookie(HttpMethod.Get, new Uri(FilePath(s.Link, await FileOf(s.U.Open.Id)), UriKind.Relative), cookie);

        Assert.True(category.Headers.CacheControl!.NoStore);

        foreach (var response in new[] { opened, refused, category, file })
        {
            Assert.Equal("noindex, nofollow", Assert.Single(response.Headers.GetValues("X-Robots-Tag")));
        }
    }

    // so that whoever reviews the links can tell which are still in use
    [Fact]
    public async Task OpeningItIsNotedAndTryingToIsNot()
    {
        var s = await Setup();

        await using var conn = _fixture.SetupDataSource.CreateConnection();
        async Task<bool> Used() => await conn.ExecuteScalarAsync<bool>("SELECT last_used IS NOT NULL FROM media.share_link WHERE id = @link;", new { link = s.Link });

        await Sql("UPDATE media.share_link SET revoked_at = NOW() WHERE id = @link;", new { link = s.Link });
        (await Open(s.LinkToken)).Dispose();
        Assert.False(await Used());

        await Sql("UPDATE media.share_link SET revoked_at = NULL WHERE id = @link;", new { link = s.Link });
        (await Open(s.LinkToken)).Dispose();
        Assert.True(await Used());
    }

    sealed record Shared(Universe U, Guid Link, string LinkToken, Guid Original, Guid WaitingFile, Guid ElsewhereFile);

    async Task<Shared> Setup()
    {
        var u = await RestrictionUniverse.Create(_fixture);
        var (original, waiting, waitingFile, elsewhere, elsewhereFile) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());

        // each has its file on disk, so that a refusal is not for want of one
        string PathOf(string name) => $"/assets/2001/restrict-{u.Tag}/{name}.avif";

        await Sql(
            """
            UPDATE media.category SET owner_id = @friend WHERE id = @category;

            INSERT INTO media.media (id, type_id, created, created_by, modified, modified_by) VALUES
                (@waiting,   @photo, NOW(), @friend, NOW(), @friend),
                (@elsewhere, @photo, NOW(), @friend, NOW(), @friend);

            INSERT INTO media.category_submission (category_id, media_id, submitted_by, created)
            VALUES (@category, @waiting, @friend, NOW());

            INSERT INTO media.file (id, media_id, type_id, scale_id, width, height, bytes, path) VALUES
                (@original,      @open,      @photo, @src,   320, 240, 1, @originalPath),
                (@waitingFile,   @waiting,   @photo, @scale, 320, 240, 1, @waitingPath),
                (@elsewhereFile, @elsewhere, @photo, @scale, 320, 240, 1, @elsewherePath);
            """,
            new
            {
                friend = u.Friend,
                category = u.Category,
                open = u.Open.Id,
                waiting,
                elsewhere,
                original,
                waitingFile,
                elsewhereFile,
                photo = Constants.TYPE_PHOTO,
                src = Constants.SCALE_SRC,
                scale = Constants.SCALE_QVG_FILL,
                originalPath = PathOf("original"),
                waitingPath = PathOf("waiting"),
                elsewherePath = PathOf("elsewhere")
            });

        foreach (var path in new[] { PathOf("original"), PathOf("waiting"), PathOf("elsewhere"), u.Open.Path, u.Spare.Path, u.Covered.Path, u.AdminOnly.Path, u.OutsiderOnly.Path })
        {
            var file = Path.Combine(ApiFactory.AssetRoot, AssetPathBuilder.ToRelativeFilePath(path));

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, ApiFactory.StubRendition(path), Token);
        }

        using var owner = Client(u.FriendExternalId, ApiScopes.MediaWrite);
        using var response = await owner.PostAsJsonAsync("/api/v1/share-links", new { categoryId = u.Category }, JsonOptions, Token);

        response.EnsureSuccessStatusCode();

        var link = (await response.Content.ReadFromJsonAsync<ShareLink>(JsonOptions, Token))!;

        return new Shared(u, link.Id, link.Token!, original, waitingFile, elsewhereFile);
    }

    async Task Sql(string statement, object param)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        await conn.ExecuteAsync(statement, param);
    }

    async Task<Guid> FileOf(Guid media)
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();

        return await conn.QuerySingleAsync<Guid>(
            "SELECT id FROM media.file WHERE media_id = @media AND scale_id <> @src;",
            new { media, src = Constants.SCALE_SRC });
    }

    async Task<HttpResponseMessage> Open(string? linkToken)
    {
        using var anybody = Factory.CreateClient();

        return await anybody.PostAsJsonAsync(ROUTE, new { token = linkToken }, JsonOptions, Token);
    }

    async Task<string> OpenCookie(Shared s)
    {
        using var response = await Open(s.LinkToken);

        response.EnsureSuccessStatusCode();
        Assert.Equal(s.Link, (await Session(response)).Id);

        return response.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
    }

    async Task<SharedCategory> Category(Shared s, string cookie)
    {
        using var response = await SendWithCookie(HttpMethod.Get, Uri(s.Link), cookie);

        response.EnsureSuccessStatusCode();

        return (await response.Content.ReadFromJsonAsync<SharedCategory>(JsonOptions, Token))!;
    }

    async Task<HttpStatusCode> Status(string path, string cookie)
    {
        using var response = await SendWithCookie(HttpMethod.Get, new Uri(path, UriKind.RelativeOrAbsolute), cookie);

        return response.StatusCode;
    }

    IEnumerable<RouteEndpoint> Endpoints() =>
        Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();

    // an address the route answers to
    static string Fill(RouteEndpoint endpoint) =>
        string.Join('/', endpoint.RoutePattern.PathSegments.Select(segment =>
            string.Concat(segment.Parts.Select(part => part switch
            {
                Microsoft.AspNetCore.Routing.Patterns.RoutePatternLiteralPart literal => literal.Content,
                Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart { Name: "version" } => "1",
                Microsoft.AspNetCore.Routing.Patterns.RoutePatternParameterPart { ParameterPolicies: var p } when p.Any(x => x.Content == "guid") => Guid.Empty.ToString(),
                _ => "1"
            }))))
            .Insert(0, "/");

    static async Task<SharedSession> Session(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<SharedSession>(JsonOptions, Token))!;

    static string[] Names(JsonElement element) =>
        [.. element.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    static Uri Uri(Guid link) => new($"{ROUTE}/{link}", UriKind.Relative);

    static string FilePath(Guid link, Guid file) => $"{ROUTE}/{link}/files/{file}";
}
