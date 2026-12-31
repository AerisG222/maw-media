namespace MawMedia.Services;

// the name of an uploaded file, which is kept exactly as it came, in any language.  it is shown and
// given back, but never part of a path
public static class UploadName
{
    public const int MAX_LENGTH = 255;

    // raw files stay with the publisher.  only so that somebody is told before sending 5 GB: what a
    // file really is gets looked at when it is processed
    public static IReadOnlyList<string> Extensions { get; } = [".jpg", ".jpeg", ".heic", ".heif", ".png", ".webp", ".avif", ".mov", ".mp4"];

    // without a path some browsers put in front, or null for one that can not be taken
    public static string? Clean(string? name)
    {
        var file = name?[(name.LastIndexOfAny(['/', '\\']) + 1)..];

        return string.IsNullOrWhiteSpace(file) || file.Length > MAX_LENGTH || file.Any(char.IsControl)
            ? null
            : file;
    }

    public static bool IsSupported(string name) =>
        Extensions.Contains(Path.GetExtension(name), StringComparer.OrdinalIgnoreCase);
}
