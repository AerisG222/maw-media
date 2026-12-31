using MawMedia.Processing.Metadata;
using MawMedia.Processing.Scale;
using MawMedia.Processing.Work;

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
        var scales = ScalePlan.For(width, height, includePosters: false);

        Assert.Equal(expected, string.Join(' ', scales.Select(s => s.IsMaxFit ? $"{s.Scale.Code}*" : s.Scale.Code)));
    }

    [Fact]
    public void Scales_OfAVideoEachHaveAPoster()
    {
        var scales = ScalePlan.For(1920, 1080, includePosters: true).ToList();

        Assert.Equal(
            scales.Where(s => !s.Scale.IsPoster).Select(s => (s.Scale.Code, s.IsMaxFit)),
            scales.Where(s => s.Scale.IsPoster).Select(s => (s.Scale.Code, s.IsMaxFit))
        );
    }

    [Theory]
    [InlineData(MediaType.Image, 4000, 3000, ProcessingStage.Preview, "qqvg qqvg-fill qvg qvg-fill nhd")]
    [InlineData(MediaType.Image, 4000, 3000, ProcessingStage.View, "full-hd")]
    [InlineData(MediaType.Image, 4000, 3000, ProcessingStage.Play, "")]
    [InlineData(MediaType.Image, 4000, 3000, ProcessingStage.Rest, "qhd 4k 5k full")]
    // nothing larger than what the preview has, but for the one to download
    [InlineData(MediaType.Image, 400, 300, ProcessingStage.View, "")]
    [InlineData(MediaType.Image, 400, 300, ProcessingStage.Rest, "full")]
    // a video shows by its poster, and plays later
    [InlineData(MediaType.Video, 1920, 1080, ProcessingStage.Preview, "qqvg.poster qqvg-fill.poster qvg.poster qvg-fill.poster nhd.poster")]
    [InlineData(MediaType.Video, 1920, 1080, ProcessingStage.View, "full-hd.poster")]
    [InlineData(MediaType.Video, 1920, 1080, ProcessingStage.Play, "qqvg qqvg-fill qvg qvg-fill nhd")]
    [InlineData(MediaType.Video, 1920, 1080, ProcessingStage.Rest, "full-hd full full.poster")]
    public void AStage_MakesItsShareOfTheScales(MediaType type, int width, int height, ProcessingStage stage, string expected) =>
        Assert.Equal(expected, string.Join(' ', ScalePlan.ForStage(stage, type, width, height).Select(s => s.IsPoster ? $"{s.Code}.poster" : s.Code)));

    // nothing is forgotten, or made twice
    [Theory]
    [InlineData(MediaType.Image, 4000, 3000)]
    [InlineData(MediaType.Image, 100, 80)]
    [InlineData(MediaType.Video, 3840, 2160)]
    [InlineData(MediaType.Video, 320, 240)]
    public void TheStages_MakeEverythingBetweenThem(MediaType type, int width, int height) =>
        Assert.Equal(
            ScalePlan.For(width, height, type == MediaType.Video).Select(s => s.Scale.ToString()).Order(),
            Enum.GetValues<ProcessingStage>().SelectMany(s => ScalePlan.ForStage(s, type, width, height)).Select(s => s.ToString()).Order());

    [Fact(Skip = "skip by default as this takes a while - intended for manual execution")]
    public async Task Samples_CanBe_Scaled()
    {
        var dst = Directory.CreateTempSubdirectory("maw-scale-");

        try
        {
            foreach (var (path, type) in new[] { (Constants.JPG, MediaType.Image), (Constants.MP4, MediaType.Video) })
            {
                var file = Constants.Sample(path);
                var (width, height) = (await new ExifExporter().Export(file, TestContext.Current.CancellationToken)).GetDisplayDimensions(type);

                var scaled = await new MediaScaler().Scale(new MediaSource(file, type, width, height), dst, TestContext.Current.CancellationToken);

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
