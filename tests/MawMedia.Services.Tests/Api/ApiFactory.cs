using System.Security.Cryptography;
using MawMedia.Services;
using MawMedia.Services.Abstractions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace MawMedia.Services.Tests.Api;

// hosts the real api over TestServer.  no kestrel means no certificate, which is
// what makes this workable without the production dev secrets.
//
// settings arrive as environment variables rather than through
// ConfigureAppConfiguration: Program.cs reads builder.Configuration while it is
// still registering services, which happens before the factory's configuration
// callbacks are applied, so an in-memory source would be too late to be seen by
// AddCustomDataProtection and friends.
public class ApiFactory
    : WebApplicationFactory<Program>
{
    public const string AUDIENCE = "https://test-media.mikeandwan.us";

    // the browser origin the api is configured to trust.  without an origin
    // configured the cors middleware disables itself entirely, which is what let
    // a missing verb ship unnoticed - every test here speaks to the api directly
    // and never sends an Origin header, so nothing preflighted anything.
    public const string ORIGIN = "https://test-photos.mikeandwan.us";

    // stands in for the provider's keys, which are otherwise fetched from it.  only for the id
    // tokens in RecentSignIn: TestAuthHandler takes the place of access tokens
    public const string ISSUER = "https://test-login.mikeandwan.us/";

    public static readonly RsaSecurityKey ProviderKey = new(RSA.Create(2048)) { KeyId = "test" };

    static readonly Lock _envLock = new();

    readonly string _scratchDir;

    public ApiFactory(string connectionString)
    {
        _scratchDir = Path.Combine(Path.GetTempPath(), $"maw-media-api-tests-{Guid.CreateVersion7()}");

        var dataProtection = CreateDir("data-protection");

        lock (_envLock)
        {
            Set("Npgsql__ConnectionString", connectionString);
            Set("CorsOriginUrls__0", ORIGIN);
            Set("OAuth__Authority", "https://test-login.mikeandwan.us");
            Set("OAuth__Audience", AUDIENCE);
            Set("DataProtection__Path", dataProtection);
            Set("Assets__RootDirectory", SharedAssetRoot.Value);
            Set("Faces__RootDirectory", SharedFaceRoot.Value);
            // a sibling of the asset root, never inside it - PlaceCoverStore refuses
            // to start when the two overlap, because that branch is served
            // unauthenticated
            Set("PlaceCovers__RootDirectory", SharedCoverRoot.Value);
            Set("Upload__RootDirectory", SharedUploadRoot.Value);
            // or the tests would need that much room
            Set("Upload__MinFreeBytes", "0");
            Set("CategoryDownload__RootDirectory", SharedDownloadRoot.Value);
            Set("CategoryDownload__CleanIntervalInMinutes", "60");
            Set("CategoryDownload__MinAgeBeforeDeleteInMinutes", "60");
        }
    }

    // the asset and cover roots are shared by every factory, unlike the per-test
    // scratch directories above, and they have to be.
    //
    // these settings reach the host as environment variables, which are global to
    // the process: with tests running 32 wide, one factory can overwrite
    // Assets__RootDirectory between another factory writing it and that other
    // factory's host reading it.  every read path composes urls from the stored
    // path without touching a file, so this never mattered before - publishing a
    // cover is the first operation that actually opens one, and it would fail
    // intermittently against a directory belonging to a different test.
    //
    // sharing removes the race rather than narrowing it: whichever value wins,
    // every host sees the same tree.  the asset tree is read-only fixture data, and
    // covers and face crops are both named by a guid the test owns, so none of the
    // three can collide between tests.
    //
    // the face root is here for the same reason and was added later: it kept the
    // per-test directory long after assets and covers had moved, and
    // PutImageStoresBytesThatCanBeReadBack - which writes a crop through one host
    // and reads it back through the same one - failed intermittently because
    // another factory had overwritten the variable in between.
    static readonly Lazy<string> SharedAssetRoot = new(MaterializeAssets);

    // where the test host serves /assets from, for a test that needs a file on disk
    // the fixture renditions do not provide
    public static string AssetRoot => SharedAssetRoot.Value;
    static readonly Lazy<string> SharedCoverRoot = new(() => SharedDir("place-covers"));
    static readonly Lazy<string> SharedFaceRoot = new(() => SharedDir("faces"));

    // the download root joined them last, for the same reason: the category zip
    // tests are the first to write an archive, and one built through a host whose
    // variable another factory had just overwritten went to that factory's scratch
    // directory - already deleted when its test finished.  archives are named for
    // the user and category a test owns, so sharing cannot collide either.
    static readonly Lazy<string> SharedDownloadRoot = new(() => SharedDir("download"));

    // and uploads after that.  UploadingANameAlreadyTakenIsAConflict stores a file
    // and then sends the same name again; when its host had read another factory's
    // variable, that factory could finish and delete its scratch directory in
    // between, taking the first upload with it, and the duplicate was accepted.
    // the test names its file with a fresh guid, so sharing cannot collide.
    static readonly Lazy<string> SharedUploadRoot = new(() => SharedDir("upload"));

    // where the test host keeps uploads, for a test that looks at what is left there
    public static string UploadRoot => SharedUploadRoot.Value;

    // a stub rather than a real avif - nothing in this system decodes a cover, it
    // is copied byte for byte.  the body is derived from the path so every
    // rendition differs, which is what lets a test prove *which* one was published
    // rather than merely that something was.
    public static byte[] StubRendition(string path) =>
        [.. new byte[] { 0x00, 0x00, 0x00, 0x1C, 0x66, 0x74, 0x79, 0x70 },
           .. System.Text.Encoding.UTF8.GetBytes(path)];

    static string SharedDir(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "maw-media-api-tests-shared", name);

        Directory.CreateDirectory(path);

        return path;
    }

    // the seeder writes media.file rows, but nothing puts bytes on disk - which is
    // fine for every read path, because they only ever compose urls from the
    // stored path.  publishing a place cover is the one operation that actually
    // opens the file, so the fixture renditions are materialized here.
    //
    // the contents are a stub rather than a real avif.  nothing in this system
    // decodes a cover: it is copied byte for byte, which is exactly why the
    // originals must never be the source - see media.get_place_cover_candidate.
    static string MaterializeAssets()
    {
        var root = SharedDir("assets");

        foreach (var path in new[]
        {
            Constants.FILE_NATURE_1.Path,
            Constants.FILE_NATURE_2.Path,
            Constants.FILE_TRAVEL_1.Path,
            Constants.FILE_PLACE_MA.Path,
            Constants.FILE_PLACE_OVERRIDE.Path,
            Constants.FILE_PLACE_UK.Path,
            Constants.FILE_NATURE_1_COVER.Path,
            Constants.FILE_TRAVEL_1_COVER.Path,
            Constants.FILE_PLACE_MA_COVER.Path,
            Constants.FILE_PLACE_OVERRIDE_COVER.Path
        })
        {
            // resolved through the same helper production uses, so the fixture
            // tree is laid out the way the application will look for it
            var file = Path.Combine(root, AssetPathBuilder.ToRelativeFilePath(path));

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);

            File.WriteAllBytes(file, StubRendition(path));
        }

        return root;
    }

    // the scope value the api will demand, qualified the way Auth0 does it
    public static string QualifiedScope(string scope) => $"{AUDIENCE}/{scope}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureTestServices(services =>
        {
            // background workers have nothing to do here, and the location
            // corrector would immediately start polling
            services.RemoveAll<IHostedService>();

            // no live calls to wikipedia from tests
            services.RemoveAll<IWikipediaSummaryClient>();
            services.AddSingleton<IWikipediaSummaryClient, FakeWikipediaSummaryClient>();

            services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, opts =>
            {
                var provider = new OpenIdConnectConfiguration { Issuer = ISSUER };

                provider.SigningKeys.Add(ProviderKey);

                opts.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(provider);
            });

            services
                .AddAuthentication(TestAuthHandler.SCHEME)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SCHEME, _ => { });

            // AddCustomAuth already pointed the defaults at JwtBearer, so they are
            // reset explicitly rather than relying on registration order
            services.Configure<AuthenticationOptions>(opts =>
            {
                opts.DefaultScheme = TestAuthHandler.SCHEME;
                opts.DefaultAuthenticateScheme = TestAuthHandler.SCHEME;
                opts.DefaultChallengeScheme = TestAuthHandler.SCHEME;
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        if (disposing && Directory.Exists(_scratchDir))
        {
            Directory.Delete(_scratchDir, true);
        }
    }

    static void Set(string key, string value) => Environment.SetEnvironmentVariable(key, value);

    string CreateDir(string name)
    {
        var path = Path.Combine(_scratchDir, name);

        Directory.CreateDirectory(path);

        return path;
    }
}
