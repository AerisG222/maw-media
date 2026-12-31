namespace MawMedia.Processing.Tests;

public static class Constants
{
    // too large for the repository, so they are only on the machine that publishes
    public const string DNG = "/home/mmorano/maw-media-publisher/DSC_1811.dng";
    public const string NEF = "/home/mmorano/maw-media-publisher/DSC_1812.NEF";
    public const string JPG = "/home/mmorano/maw-media-publisher/PXL_20251004_183057915.jpg";
    public const string MP4 = "/home/mmorano/maw-media-publisher/PXL_20251003_234402018.mp4";

    static readonly string _directory = Path.GetDirectoryName(DNG)!;

    // skips the test where there are no samples at all, as in ci.  where the directory exists,
    // a file missing from it is still a failure
    public static FileInfo Sample(string path)
    {
        Assert.SkipUnless(Directory.Exists(_directory), $"needs the sample media in {_directory}");

        var file = new FileInfo(path);

        Assert.True(file.Exists, $"{path} is missing");

        return file;
    }
}
