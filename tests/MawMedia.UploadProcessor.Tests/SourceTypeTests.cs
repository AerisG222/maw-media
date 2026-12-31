using System.Text;

namespace MawMedia.UploadProcessor.Tests;

public class SourceTypeTests
{
    [Theory]
    [InlineData("ÿØÿà..JFIF", ".jpg")]
    [InlineData("\u0089PNG\r\n\u001a\n....", ".png")]
    [InlineData("RIFF1234WEBPVP8 ", ".webp")]
    [InlineData("....ftypheic....", ".heic")]
    [InlineData("....ftypmif1....", ".heic")]
    [InlineData("....ftypavif....", ".avif")]
    [InlineData("....ftypisom....", ".mp4")]
    [InlineData("....ftypmp42....", ".mp4")]
    [InlineData("....ftypqt  ....", ".mov")]
    [InlineData("....moov........", ".mov")]
    // what magick or ffmpeg would do more with than anybody asked for, and what they would not show
    [InlineData("<svg xmlns=\"http", null)]
    [InlineData("<?xml version=\"1", null)]
    [InlineData("%PDF-1.7 .......", null)]
    [InlineData("%!PS-Adobe-3.0  ", null)]
    [InlineData("push graphic-con", null)]
    [InlineData("#EXTM3U\n........", null)]
    [InlineData("ffconcat version", null)]
    [InlineData("GIF89a..........", null)]
    [InlineData("RIFF1234AVI LIST", null)]
    [InlineData("II*\0............", null)]
    [InlineData("....ftypcrx ....", null)]
    [InlineData("....ftypM4A ....", null)]
    [InlineData("ÿØ", null)]
    [InlineData("", null)]
    public void AFileIsWhatItBeginsLike(string header, string? extension) =>
        Assert.Equal(extension, SourceType.Detect(Encoding.Latin1.GetBytes(header))?.Extension);
}
