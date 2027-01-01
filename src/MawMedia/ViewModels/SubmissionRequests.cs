namespace MawMedia.ViewModels;

// Wait has them wait to be approved, by somebody who could show them to everybody at once
public sealed record AddMediaRequest(
    Guid[]? MediaIds,
    bool Wait = false
);

public sealed record RemoveMediaRequest(
    Guid[]? MediaIds
);

public sealed record MoveMediaRequest(
    Guid[]? MediaIds,
    Guid CategoryId
);

// with Groups, only those of the groups the category is shared with see them
public sealed record ApproveMediaRequest(
    Guid[]? MediaIds,
    Guid[]? Groups
);

public sealed record DeclineMediaRequest(
    Guid[]? MediaIds,
    string? Reason
);

public sealed record CanContributeRequest(
    bool CanContribute
);
