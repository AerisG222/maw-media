using MawMedia.Models;

namespace MawMedia.Services.Abstractions;

// somebody's own ways to sign in.  externalId is always the one they are using, and the
// database works out from it whose they are
public interface ISignInRepository
{
    Task<IReadOnlyList<OwnSignIn>> GetSignIns(string externalId, CancellationToken token = default);

    // the code is null unless the outcome is Applied.  the caller must have checked that they
    // really signed in just now
    Task<(string? Code, AccessOutcome Outcome)> CreateCode(string externalId, CancellationToken token = default);

    // whose user it would add a sign-in to, or null when it can not be used
    Task<string?> GetUserName(string signInToken, SignInTokenKind kind, CancellationToken token = default);
    Task<AccessOutcome> UseToken(string externalId, string signInToken, SignInTokenKind kind, CancellationToken token = default);

    Task<AccessOutcome> Confirm(string externalId, string targetExternalId, CancellationToken token = default);
    Task<AccessOutcome> Remove(string externalId, string targetExternalId, CancellationToken token = default);
}
