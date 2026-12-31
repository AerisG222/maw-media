using MawMedia.Processing.Work;

namespace MawMedia.UploadProcessor;

sealed class UploadProcessorConfig
{
    public const string SECTION = "UploadProcessor";

    // what admins see it as
    public string Name { get; set; } = Environment.MachineName;

    // up to and including the version, ending in a slash
    public Uri? ApiUrl { get; set; }

    // where a program gets a token for its id and secret (oauth client credentials)
    public Uri? TokenUrl { get; set; }

    public string Audience { get; set; } = "";

    public string ClientId { get; set; } = "";

    public string ClientSecret { get; set; } = "";

    // the stages it takes, separated by commas.  a single setting rather than a list, as those in a list of
    // appsettings.json can only be replaced one by one from the environment, and never made fewer
    public string Stages { get; set; } = "";

    // needs room for the largest file there can be, and as much again for what is made of it
    public string ScratchDirectory { get; set; } = "";

    public int PollSeconds { get; set; } = 5;

    public IReadOnlyList<ProcessingStage> GetStages() =>
        [.. Stages
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(s => Enum.TryParse<ProcessingStage>(s, ignoreCase: true, out var stage) && Enum.IsDefined(stage)
                ? stage
                : throw new InvalidOperationException($"There is no stage {s}: it can be any of {string.Join(", ", Enum.GetNames<ProcessingStage>()).ToLowerInvariant()}."))
            .Distinct()];

    // the names of those that are not there.  said at the start, rather than one at a time as they are needed
    public IEnumerable<string> FindMissing()
    {
        foreach (var (name, value) in new[]
        {
            (nameof(Name), Name),
            (nameof(ApiUrl), ApiUrl?.ToString()),
            (nameof(TokenUrl), TokenUrl?.ToString()),
            (nameof(Audience), Audience),
            (nameof(ClientId), ClientId),
            (nameof(ClientSecret), ClientSecret),
            (nameof(Stages), Stages),
            (nameof(ScratchDirectory), ScratchDirectory)
        })
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                yield return name;
            }
        }
    }
}
