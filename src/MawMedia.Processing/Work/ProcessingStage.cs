using System.Text.Json.Serialization;

namespace MawMedia.Processing.Work;

// the parts the work on a file is split into, in the order they are done, for everybody: see
// tables/media.processing_task.sql, which has the same numbers
[JsonConverter(typeof(JsonStringEnumConverter<ProcessingStage>))]
public enum ProcessingStage
{
    // small sizes, so that it shows in the app
    [JsonStringEnumMemberName("preview")]
    Preview = 1,

    // large enough to look at
    [JsonStringEnumMemberName("view")]
    View = 2,

    // a video, small
    [JsonStringEnumMemberName("play")]
    Play = 3,

    // everything larger
    [JsonStringEnumMemberName("rest")]
    Rest = 4
}
