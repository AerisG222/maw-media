namespace MawMedia.Services.Models;

// one row of media.set_media_groups: a problem with the request, or an 'applied'
// row per media when it succeeded.  see that function for the outcomes.
sealed class MediaGroupOutcomeRow
{
    public Guid? AffectedMediaId { get; set; }
    public required string Outcome { get; set; }
    public string? Detail { get; set; }
}

// the result of media.get_media_groups
sealed class MediaGroupsRow
{
    public int Result { get; set; }
    public Guid[]? GroupIds { get; set; }
}

// one row of media.get_restricted_media
sealed class RestrictedMediaRow
{
    public Guid MediaId { get; set; }
    public required string MediaSlug { get; set; }
    public required string MediaType { get; set; }
    public Guid CategoryId { get; set; }
    public required string CategoryName { get; set; }
    public short CategoryYear { get; set; }
    public required string CategorySlug { get; set; }
    public required Guid[] GroupIds { get; set; }
    public bool IsVisibleToYou { get; set; }
}

// one row of media.set_category_groups; the same shape as media.set_media_groups
sealed class CategoryGroupOutcomeRow
{
    public Guid? AffectedMediaId { get; set; }
    public required string Outcome { get; set; }
    public string? Detail { get; set; }
}
