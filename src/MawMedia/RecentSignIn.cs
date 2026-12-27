using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace MawMedia;

// whether the caller signed in just now, rather than some time ago in a browser that has
// been open since.  asked before they may add another way to sign in, or anybody finding
// their computer unlocked could add one of their own and keep it.
//
// the access token can not say: it is renewed without the person, and does not carry when
// they signed in.  the id token does, as auth_time, when the app asked for a new sign-in.  so
// the app sends that one as well, and here it has to be from the same provider, for the same
// person and app as the access token the request came with.
//
// it says that auth0 saw them sign in.  with google and the like that can be a session google
// still had, without asking for a password, and auth0 can not force it to ask.  that is why
// somebody is also told when a sign-in is added - see docs/content-management.md, section 3.10
public sealed class RecentSignIn
{
    static readonly TimeSpan MAX_AGE = TimeSpan.FromMinutes(5);

    // how far the provider's clock may be ahead
    static readonly TimeSpan CLOCK_SKEW = TimeSpan.FromMinutes(1);

    readonly IOptionsMonitor<JwtBearerOptions> _options;
    readonly TimeProvider _clock;

    public RecentSignIn(IOptionsMonitor<JwtBearerOptions> options, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);

        _options = options;
        _clock = clock;
    }

    public async Task<bool> IsProvenBy(string? idToken, ClaimsPrincipal caller, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(caller);

        var sub = caller.FindFirstValue("sub");
        // which of the two it is depends on how the api is set up in auth0
        var app = caller.FindFirstValue("azp") ?? caller.FindFirstValue("client_id");

        if (string.IsNullOrEmpty(idToken) || string.IsNullOrEmpty(sub) || string.IsNullOrEmpty(app))
        {
            return false;
        }

        var options = _options.Get(JwtBearerDefaults.AuthenticationScheme);
        var provider = await options.ConfigurationManager!.GetConfigurationAsync(token);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(idToken, new TokenValidationParameters
        {
            ValidIssuer = provider.Issuer,
            ValidAudience = app,
            IssuerSigningKeys = provider.SigningKeys,
            // never one signed with the app's id or secret instead of the provider's key
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ClockSkew = CLOCK_SKEW
        });

        if (!result.IsValid ||
            result.SecurityToken is not JsonWebToken jwt ||
            !string.Equals(jwt.Subject, sub, StringComparison.Ordinal) ||
            !jwt.TryGetPayloadValue<long>("auth_time", out var seconds))
        {
            return false;
        }

        var age = _clock.GetUtcNow().ToUnixTimeSeconds() - seconds;

        return age <= MAX_AGE.TotalSeconds && age >= -CLOCK_SKEW.TotalSeconds;
    }
}
