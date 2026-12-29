using System.Security.Cryptography;
using System.Text;
using MawMedia.Services.Abstractions;
using Microsoft.AspNetCore.DataProtection;

namespace MawMedia.Extensions;

// with the keys that already protect the api's cookies.  old ones are kept when a new one is
// made, so a link can still be copied long after.  here and not in MawMedia.Services, as the
// jobs share that and run without asp.net
sealed class ShareLinkProtector
    : IShareLinkProtector
{
    readonly IDataProtector _protector;

    public ShareLinkProtector(IDataProtectionProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        _protector = provider.CreateProtector("MawMedia.ShareLink");
    }

    public byte[] Protect(string linkToken) => _protector.Protect(Encoding.UTF8.GetBytes(linkToken));

    public string? Unprotect(byte[] protectedToken)
    {
        try
        {
            return Encoding.UTF8.GetString(_protector.Unprotect(protectedToken));
        }
        catch (CryptographicException)
        {
            // the link itself still works, as it is found by its hash
            return null;
        }
    }
}
