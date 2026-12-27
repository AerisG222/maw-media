using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;

namespace MawMedia.Services;

// what a sign-in link or code, or an invitation, is made of: 256 random bits, of which the database keeps only
// a hash.  a plain hash will do, as there is nothing to guess
static class SignInToken
{
    public static string Create() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
}
