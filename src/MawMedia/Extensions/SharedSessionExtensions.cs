using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace MawMedia.Extensions;

// a browser cannot send the token of a view only link with an <img>, so the page trades it for
// this cookie, as AssetSessionExtensions does for somebody signed in.
//
// it is no authentication scheme, so there is no user for any other route to mistake it for.  it
// names one link and nothing more: whether that still works is asked of the database each time,
// so the cookie does not have to know when the link is turned off.
//
// its path is the one link's, which is why it is not a __Host- cookie.  the browser sends it
// nowhere else, and two links open at once each have their own.  one planted by a sibling
// subdomain would still have to name the link in the address.
public static class SharedSessionExtensions
{
    const string CookieName = "__Secure-maw-media-shared";

    // the page has the token, and trades it again
    static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(1);

    public static TimeSpan StartSharedSession(this HttpContext ctx, Guid linkId, string path, DateTimeOffset? linkExpires)
    {
        var now = DateTimeOffset.UtcNow;
        var expires = linkExpires < now + MaxLifetime ? linkExpires.Value : now + MaxLifetime;

        ctx.Response.Cookies.Append(
            CookieName,
            Protector(ctx).Protect(linkId.ToString(), expires),
            new CookieOptions
            {
                Expires = expires,
                HttpOnly = true,
                IsEssential = true,
                Path = path,
                SameSite = SameSiteMode.Strict,
                Secure = true
            }
        );

        return expires - now;
    }

    public static bool HasSharedSession(this HttpContext ctx, Guid linkId)
    {
        if (!ctx.Request.Cookies.TryGetValue(CookieName, out var cookie))
        {
            return false;
        }

        try
        {
            return Guid.TryParse(Protector(ctx).Unprotect(cookie), out var id) && id == linkId;
        }
        catch (CryptographicException)
        {
            // expired, altered, or its key is lost
            return false;
        }
    }

    static ITimeLimitedDataProtector Protector(HttpContext ctx) =>
        ctx.RequestServices
            .GetRequiredService<IDataProtectionProvider>()
            .CreateProtector("MawMedia.SharedSession")
            .ToTimeLimitedDataProtector();
}
