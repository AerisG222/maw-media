using MawMedia.Processing.Metadata;
using MawMedia.Processing.Scale;

namespace MawMedia.Processing.Tests;

public class ScaleTests
{
    // a star is the largest scale the media already fits in, which is copied from full
    [Theory]
    // too tall for 5k
    [InlineData(4000, 3000, "qqvg qqvg-fill qvg qvg-fill nhd full-hd qhd 4k 5k full")]
    [InlineData(1920, 1080, "qqvg qqvg-fill qvg qvg-fill nhd full-hd* full")]
    [InlineData(1080, 1920, "qqvg qqvg-fill qvg qvg-fill nhd full-hd qhd 4k* full")]
    // qqvg and qqvg-fill are the same size, and only the first is made for something this small
    [InlineData(100, 80, "qqvg* full")]
    public void Scales_AreThoseSmallerThanTheMediaAndTheFirstItFits(int width, int height, string expected)
    {
        var scales = MediaScaler.GetScalesForDimensions(width, height, includePosters: false);

        Assert.Equal(expected, string.Join(' ', scales.Select(s => s.IsMaxFit ? $"{s.Scale.Code}*" : s.Scale.Code)));
    }

    [Fact]
    public void Scales_OfAVideoEachHaveAPoster()
    {
        var scales = MediaScaler.GetScalesForDimensions(1920, 1080, includePosters: true).ToList();

        Assert.Equal(
            scales.Where(s => !s.Scale.IsPoster).Select(s => (s.Scale.Code, s.IsMaxFit)),
            scales.Where(s => s.Scale.IsPoster).Select(s => (s.Scale.Code, s.IsMaxFit))
        );
    }

    [Fact(Skip = "skip by default as this takes a while - intended for manual execution")]
    public async Task Samples_CanBe_Scaled()
    {
        var dst = Directory.CreateTempSubdirectory("maw-scale-");

        try
        {
            foreach (var (path, type) in new[] { (Constants.JPG, MediaType.Image), (Constants.MP4, MediaType.Video) })
            {
                var file = Constants.Sample(path);
                var (width, height) = (await new ExifExporter().Export(file)).GetDisplayDimensions(type);

                var scaled = await new MediaScaler().Scale(new MediaSource(file, type, width, height), dst);

                Assert.All(scaled, s => Assert.True(s.File.Exists));
                Assert.Contains(scaled, s => s.Scale.Code == "full");
            }
        }
        finally
        {
            dst.Delete(recursive: true);
        }
    }
}
