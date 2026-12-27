using NodaTime;

namespace MawMedia.ViewModels;

// InLibrary is for admins: the category belongs to nobody, rather than to them
public sealed record CreateCategoryRequest(
    string Name,
    LocalDate EffectiveDate,
    bool InLibrary = false
);

public sealed record UpdateCategoryRequest(
    string Name,
    LocalDate EffectiveDate
);
