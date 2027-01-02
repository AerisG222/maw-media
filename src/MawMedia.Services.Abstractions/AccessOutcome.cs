namespace MawMedia.Services.Abstractions;

// mirrors the integers the functions that manage access return, which
// media.can_manage_user lists with their meanings
public enum AccessOutcome
{
    Applied = 0,
    NotAllowed = 1,
    NotFound = 2,
    Self = 3,
    Protected = 4,
    UnknownGroup = 5,
    UnknownRole = 6,
    UnknownPermission = 7,
    BeyondYourOwn = 8,
    DuplicateName = 9,
    InUse = 10,
    EmailInUse = 11,
    UserDisabled = 12,
    AdminGroupFollowsRole = 13,
    InvalidToken = 14,
    SignInTaken = 15,
    LastSignIn = 16,
    SignInUnconfirmed = 17,
    InvitationForSomebodyElse = 18,
    TooManyInvitations = 19,
    DeclinedBefore = 20,
    TooManySubmissions = 21,
    EndsInThePast = 22,
    RemovedBefore = 23,
    InAnotherCategory = 24,
    OverAllowance = 25,
    CopyIsThere = 26,
    MayNotOwn = 27
}
