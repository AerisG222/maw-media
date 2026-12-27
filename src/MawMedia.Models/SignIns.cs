using System.Text.Json.Serialization;
using NodaTime;

namespace MawMedia.Models;

// one of somebody's own ways to sign in.  one that is not confirmed was added since they
// had another, and they have not yet said that it is theirs
public sealed record OwnSignIn(
    string ExternalId,
    string Name,
    string Email,
    Instant Created,
    bool IsCurrent,
    bool IsConfirmed
);

// for the web app to make an address of
public sealed record SignInLink(
    string Token,
    Instant Expires
);

// the kinds media.sign_in_token has
[JsonConverter(typeof(JsonStringEnumConverter<SignInTokenKind>))]
public enum SignInTokenKind
{
    // sent to somebody
    Link,
    // kept in the browser of whoever asked for it
    Code
}
