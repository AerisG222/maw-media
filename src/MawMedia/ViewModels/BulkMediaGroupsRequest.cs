namespace MawMedia.ViewModels;

public sealed record BulkMediaGroupsRequest(
    Guid[] MediaIds,
    Guid[] Groups
);
