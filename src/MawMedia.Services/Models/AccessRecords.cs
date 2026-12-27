using NodaTime;

namespace MawMedia.Services.Models;

// properties rather than positional records, for the reason UserStateRecord gives

sealed class AccessUserRecord
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required string Email { get; set; }
    public string? PictureUrl { get; set; }
    public Instant Created { get; set; }
    public Instant? DisabledAt { get; set; }
    public bool IsPrimaryAdmin { get; set; }
    public bool CanManage { get; set; }
    public required Guid[] GroupIds { get; set; }
    public required Guid[] RoleIds { get; set; }
}

sealed class InviterRecord
{
    public Guid UserId { get; set; }
    public Guid InvitedBy { get; set; }
    public required string InvitedByName { get; set; }
}

sealed class SignInRecord
{
    public required string ExternalId { get; set; }
    public Guid? UserId { get; set; }
    public required string Name { get; set; }
    public required string Email { get; set; }
    public bool EmailVerified { get; set; }
    public string? PictureUrl { get; set; }
    public Instant Created { get; set; }
    public Instant? RejectedAt { get; set; }
    public Guid? EmailUserId { get; set; }
    public bool IsConfirmed { get; set; }
}

sealed class RoleRecord
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public bool IsSystem { get; set; }
    public required string[] Permissions { get; set; }
}

sealed class AuditEventRecord
{
    public Guid Id { get; set; }
    public Instant Created { get; set; }
    public Guid UserId { get; set; }
    public required string UserName { get; set; }
    public required string Action { get; set; }
    public required string SubjectType { get; set; }
    public Guid? SubjectId { get; set; }
    public string? SubjectName { get; set; }
    public required string Detail { get; set; }
}
