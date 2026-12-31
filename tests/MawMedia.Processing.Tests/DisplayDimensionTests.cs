using System.Text.Json;
using MawMedia.Processing.Metadata;

namespace MawMedia.Processing.Tests;

public class DisplayDimensionTests
{
    public static TheoryData<MediaType, int?, int, int> Samples => new()
    {
        // stored as 1920x1080 by exif, displayed after rotation
        { MediaType.Video, null, 1920, 1080 },
        { MediaType.Video, 0,    1920, 1080 },
        { MediaType.Video, 90,   1080, 1920 },
        { MediaType.Video, 180,  1920, 1080 },
        { MediaType.Video, 270,  1080, 1920 },
        { MediaType.Video, -90,  1080, 1920 },
        // of a heic, say, which has the orientation as well.  see below
        { MediaType.Image, 90,   1920, 1080 },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void DisplayDimensions_AccountForVideoRotation(MediaType type, int? rotation, int expectedWidth, int expectedHeight)
    {
        var composite = rotation == null
            ? ""
            : $$""", "Composite": { "Rotation": { "desc": "Rotation", "val": {{rotation}} } }""";

        var json = JsonDocument.Parse(
            $$"""
            {
                "QuickTime": {
                    "ImageWidth": { "desc": "Image Width", "val": 1920 },
                    "ImageHeight": { "desc": "Image Height", "val": 1080 }
                }{{composite}}
            }
            """
        );

        var (width, height) = new ExifInfo(json.RootElement).GetDisplayDimensions(type);

        Assert.Equal(expectedWidth, width);
        Assert.Equal(expectedHeight, height);
    }

    // photos say it another way.  5 to 8 are a quarter turn
    [Theory]
    [InlineData(1, 1920, 1080)]
    [InlineData(3, 1920, 1080)]
    [InlineData(6, 1080, 1920)]
    [InlineData(8, 1080, 1920)]
    public void DisplayDimensions_AccountForPhotoOrientation(int orientation, int expectedWidth, int expectedHeight)
    {
        var json = JsonDocument.Parse(
            $$"""
            {
                "File": {
                    "ImageWidth": { "desc": "Image Width", "val": 1920 },
                    "ImageHeight": { "desc": "Image Height", "val": 1080 }
                },
                "EXIF": { "Orientation": { "desc": "Orientation", "num": {{orientation}}, "val": "Rotate" } }
            }
            """
        );

        Assert.Equal((expectedWidth, expectedHeight), new ExifInfo(json.RootElement).GetDisplayDimensions(MediaType.Image));
    }
}
