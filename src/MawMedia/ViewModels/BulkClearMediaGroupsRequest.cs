namespace MawMedia.ViewModels;

public sealed record BulkClearMediaGroupsRequest(
    Guid[] MediaIds
);
