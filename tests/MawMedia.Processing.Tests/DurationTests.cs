using MawMedia.Processing.Metadata;

namespace MawMedia.Processing.Tests;

public class DurationTests
{
    [Fact]
    public async Task ValidVideo_CanRead_Duration()
    {
        var file = Constants.Sample(Constants.MP4);

        var di = new DurationInspector();
        var duration = await di.Inspect(file, TestContext.Current.CancellationToken);

        Assert.Equal(31.792544, duration, 0.00001);
    }
}
