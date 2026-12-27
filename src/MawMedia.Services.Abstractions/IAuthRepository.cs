using MawMedia.Models;
using NodaTime;

namespace MawMedia.Services.Abstractions;

public interface IAuthRepository
{
    Task<bool> GetIsAdmin(Guid userId, CancellationToken token = default);
    Task<IUserState> GetUserState(string externalId, CancellationToken token = default);
    Task<IUserState> OnboardExternalIdentity(CancellationToken token = default);

    // when what they may see last changed in a way that syncing by a category's modified would
    // miss, or null if it never has.  not cached, unlike the state
    Task<Instant?> GetAccessChanged(Guid userId, CancellationToken token = default);
}
