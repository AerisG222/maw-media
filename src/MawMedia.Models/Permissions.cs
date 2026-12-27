namespace MawMedia.Models;

// what somebody can be allowed to do, apart from what being an owner or an admin
// brings.  the codes in media.permission, whose seed says what each means; a test
// compares the two.
public static class Permissions
{
    public const string CategoryCreate = "category:create";
    public const string CategoryContribute = "category:contribute";
    public const string CategoryPublish = "category:publish";
    public const string CategoryEdit = "category:edit";
    public const string CategoryShare = "category:share";
    public const string CategoryDelete = "category:delete";
    public const string GpsEdit = "gps:edit";
    public const string PlaceEdit = "place:edit";
    public const string CommentModerate = "comment:moderate";
    public const string UserManage = "user:manage";

    public static readonly IReadOnlyList<string> All =
    [
        CategoryCreate,
        CategoryContribute,
        CategoryPublish,
        CategoryEdit,
        CategoryShare,
        CategoryDelete,
        GpsEdit,
        PlaceEdit,
        CommentModerate,
        UserManage
    ];
}
