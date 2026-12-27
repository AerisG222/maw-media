namespace MawMedia.Authorization.Claims;

static class Constants
{
    public const string CLAIM_USER_ID = "https://media.mikeandwan.us/claimTypes/userId";
    public const string CLAIM_USER_STATUS = "https://media.mikeandwan.us/claimTypes/userStatus";
    public const string CLAIM_IS_ADMIN = "https://media.mikeandwan.us/claimTypes/isAdmin";
    // one claim for each permission held
    public const string CLAIM_PERMISSION = "https://media.mikeandwan.us/claimTypes/permission";

    public const string USER_STATUS_ACTIVE = "active";
    public const string USER_STATUS_INACTIVE = "inactive";
}
