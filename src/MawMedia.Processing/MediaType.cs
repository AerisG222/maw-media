using System.Text.Json.Serialization;

namespace MawMedia.Processing;

// by name in what is sent to the api
[JsonConverter(typeof(JsonStringEnumConverter<MediaType>))]
public enum MediaType
{
    [JsonStringEnumMemberName("photo")]
    Image,

    [JsonStringEnumMemberName("video")]
    Video
}
