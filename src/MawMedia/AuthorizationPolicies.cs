namespace MawMedia;

public static class AuthorizationPolicies
{
    public const string User = "user";

    public const string MediaReader = "media:read";
    public const string MediaWriter = "media:write";
    public const string CommentsReader = "comments:read";
    public const string CommentsWriter = "comments:write";
    public const string LocationWriter = "location:write";
    public const string StatsReader = "stats:read";
    public const string FaceRecognitionPublisher = "face-recognition:publish";
    public const string FaceRecognitionReader = "face-recognition:read";

    // for programs, not people: see ApiScopes.MediaProcess
    public const string MediaProcessor = "media:process";

    // the scope and the permission both: the app may do this, and so may the person
    public const string UserManager = "users:manage";

    // guards the static asset branch. unlike the policies above it is never attached to an
    // endpoint - assets are served by middleware, so StaticFilesExtensions evaluates it
    // directly, so it is intentionally absent from ApiScopes.ByPolicy.  it requires media:read
    // - the scope every api route that lists media requires, so a client that cannot list a
    // photo cannot fetch its file either - and then a per file check that the caller can see it.
    public const string MediaStaticAsset = "media:static-asset";

    // guards the face crop branch of the static asset pipeline.  it carries
    // face-recognition:read rather than media:read - the whole face read side is gated
    // behind face-recognition:read so it can be revoked per client without
    // touching media access - but it is still evaluated by hand rather than
    // attached to an endpoint, so it stays out of ApiScopes.ByPolicy, which only
    // describes endpoints for OpenAPI.  it answers "may this client use the face
    // feature at all", never "may it see this face"; see StaticFilesExtensions.
    public const string FaceStaticAsset = "face:static-asset";

    // guards the place cover branch of the static asset pipeline.  like the two
    // above it is evaluated by hand rather than attached to an endpoint, so it
    // stays out of ApiScopes.ByPolicy, which only describes endpoints for OpenAPI.
    //
    // it requires an active user with media:read and nothing more.  unlike
    // MediaStaticAsset it carries no resource requirement, which is the point: a
    // cover is an admin's chosen representative of a place, and it renders for
    // anyone browsing rather than only for callers who can reach the category the
    // photograph came from.
    public const string PlaceCoverStaticAsset = "place-cover:static-asset";
}
