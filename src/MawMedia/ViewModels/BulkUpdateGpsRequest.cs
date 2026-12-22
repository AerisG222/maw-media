namespace MawMedia.ViewModels;

public sealed record BulkUpdateGpsRequest(
    Guid[]? MediaIds,
    UpdateGpsRequest? GpsCoordinate
);
