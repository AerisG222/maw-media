using NodaTime;

namespace MawMedia.Services.Models;

sealed class ManagedCategoryRecord
{
    public Guid Id { get; set; }
    public short Year { get; set; }
    public required string Slug { get; set; }
    public required string Name { get; set; }
    public LocalDate EffectiveDate { get; set; }
    public Instant Modified { get; set; }
    public Guid? OwnerId { get; set; }
    public string? OwnerName { get; set; }
    public bool IsDraft { get; set; }
    public long MediaCount { get; set; }
}
