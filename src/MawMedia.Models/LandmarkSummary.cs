namespace MawMedia.Models;

// a landmark's wikipedia overview, as the page summary api gives it.
// ThumbnailUrl is on upload.wikimedia.org - the one thing a browser loads from
// wikimedia itself
public sealed record LandmarkSummary(
    string Title,
    string? Description,
    string? Extract,
    string? ThumbnailUrl,
    string ArticleUrl
);
