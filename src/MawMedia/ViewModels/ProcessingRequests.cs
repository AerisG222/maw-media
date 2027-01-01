namespace MawMedia.ViewModels;

// everything that failed, without any
public sealed record RetryProcessingRequest(
    Guid[]? TaskIds
);
