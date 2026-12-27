namespace MawMedia.Services.Models;

sealed class KnownPersonRecord
{
    public Guid Id { get; set; }
    public string? Name { get; set; }
    public Guid[] GroupIds { get; set; } = [];
}
