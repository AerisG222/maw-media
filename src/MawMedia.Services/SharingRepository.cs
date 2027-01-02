using MawMedia.Models;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Models;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace MawMedia.Services;

public sealed class SharingRepository
    : BaseRepository, ISharingRepository
{
    public SharingRepository(
        ILogger<SharingRepository> log,
        NpgsqlConnection conn
    ) : base(log, conn)
    {

    }

    public async Task<IReadOnlyList<OwnGroup>> GetGroups(Guid userId, CancellationToken token = default) =>
        (await Query<OwnGroup>("SELECT * FROM media.get_own_groups(@userId);", new { userId }, token)).ToList();

    public async Task<IReadOnlyList<KnownPerson>> GetPeople(Guid userId, CancellationToken token = default) =>
        (await Query<KnownPersonRecord>("SELECT * FROM media.get_people(@userId);", new { userId }, token))
            .Select(p => new KnownPerson(p.Id, p.Name, p.GroupIds))
            .ToList();

    public async Task<IReadOnlyList<SharedPerson>> GetCategoryOwners(Guid userId, CancellationToken token = default) =>
        (await Query<SharedPerson>("SELECT * FROM media.get_category_owners(@userId);", new { userId }, token)).ToList();

    public async Task<IReadOnlyList<GroupMember>> GetMembers(Guid userId, Guid groupId, CancellationToken token = default) =>
        (await Query<GroupMember>("SELECT * FROM media.get_group_members(@userId, @groupId);", new { userId, groupId }, token)).ToList();

    public async Task<(Guid Id, AccessOutcome Outcome)> CreateGroup(Guid userId, string name, CancellationToken token = default)
    {
        var id = Guid.CreateVersion7();

        return (id, await Run("SELECT media.create_own_group(@userId, @id, @name);", new { userId, id, name }, token));
    }

    public async Task<AccessOutcome> UpdateGroup(Guid userId, Guid groupId, string name, CancellationToken token = default) =>
        await Run("SELECT media.update_own_group(@userId, @groupId, @name);", new { userId, groupId, name }, token);

    public async Task<AccessOutcome> DeleteGroup(Guid userId, Guid groupId, CancellationToken token = default) =>
        await Run("SELECT media.delete_own_group(@userId, @groupId);", new { userId, groupId }, token);

    public async Task<AccessOutcome> AddMember(Guid userId, Guid groupId, Guid memberId, CancellationToken token = default) =>
        await Run("SELECT media.add_group_member(@userId, @groupId, @memberId);", new { userId, groupId, memberId }, token);

    public async Task<AccessOutcome> RemoveMember(Guid userId, Guid groupId, Guid memberId, CancellationToken token = default) =>
        await Run("SELECT media.remove_group_member(@userId, @groupId, @memberId);", new { userId, groupId, memberId }, token);

    public async Task<CategorySharing?> GetCategorySharing(Guid userId, Guid categoryId, CancellationToken token = default)
    {
        // asked separately, as no rows could also be a category shared with nobody
        if (!await ExecuteScalar<bool>("SELECT media.can_change_category(@userId, @categoryId, @permission);", new { userId, categoryId, permission = Permissions.CategoryShare }, token))
        {
            return null;
        }

        var groups = await Query<SharingGroup>("SELECT * FROM media.get_category_sharing(@userId, @categoryId);", new { userId, categoryId }, token);
        var people = await Query<SharedPerson>("SELECT * FROM media.get_category_people(@userId, @categoryId);", new { userId, categoryId }, token);

        var hideLocations = await ExecuteScalar<bool>("SELECT hide_locations FROM media.category WHERE id = @categoryId;", new { categoryId }, token);

        var contributing = (await Query<Guid>("SELECT group_id FROM media.category_group WHERE category_id = @categoryId AND can_contribute;", new { categoryId }, token)).ToHashSet();

        return new CategorySharing(groups.Select(g => g with { CanContribute = contributing.Contains(g.Id) }).ToList(), people.ToList(), hideLocations);
    }

    public async Task<AccessOutcome> SetCategoryOwner(Guid userId, Guid categoryId, Guid? ownerId, CancellationToken token = default) =>
        await Run("SELECT media.set_category_owner(@userId, @categoryId, @ownerId);", new { userId, categoryId, ownerId }, token);

    public async Task<AccessOutcome> SetHideLocations(Guid userId, Guid categoryId, bool hide, CancellationToken token = default) =>
        await Run("SELECT media.set_category_hide_locations(@userId, @categoryId, @hide);", new { userId, categoryId, hide }, token);

    public async Task<AccessOutcome> SetCanContribute(Guid userId, Guid categoryId, Guid groupId, bool canContribute, CancellationToken token = default) =>
        await Run("SELECT media.set_category_contribute(@userId, @categoryId, @groupId, @canContribute);", new { userId, categoryId, groupId, canContribute }, token);

    public async Task<AccessOutcome> SetCategoryPerson(Guid userId, Guid categoryId, Guid personId, bool shared, CancellationToken token = default) =>
        await Run("SELECT media.set_category_person(@userId, @categoryId, @personId, @shared);", new { userId, categoryId, personId, shared }, token);

    public async Task<AccessOutcome> RequestShare(Guid userId, Guid categoryId, Guid groupId, CancellationToken token = default) =>
        await Run("SELECT media.request_category_share(@userId, @categoryId, @groupId);", new { userId, categoryId, groupId }, token);

    public async Task<AccessOutcome> CancelShareRequest(Guid userId, Guid categoryId, Guid groupId, CancellationToken token = default) =>
        await Run("SELECT media.cancel_share_request(@userId, @categoryId, @groupId);", new { userId, categoryId, groupId }, token);

    public async Task<IReadOnlyList<ShareRequest>> GetShareRequests(Guid userId, CancellationToken token = default) =>
        (await Query<ShareRequest>("SELECT * FROM media.get_share_requests(@userId);", new { userId }, token)).ToList();

    public async Task<AccessOutcome> DecideShareRequest(Guid userId, Guid categoryId, Guid groupId, bool approve, CancellationToken token = default) =>
        await Run("SELECT media.decide_share_request(@userId, @categoryId, @groupId, @approve);", new { userId, categoryId, groupId, approve }, token);

    async Task<AccessOutcome> Run(string sql, object param, CancellationToken token)
    {
        var outcome = (AccessOutcome)await ExecuteScalarInTransaction<int>(sql, param, token);

        if (outcome != AccessOutcome.Applied)
        {
            _log.LogWarning("Refused a change to sharing: {OUTCOME}", outcome);
        }

        return outcome;
    }
}
