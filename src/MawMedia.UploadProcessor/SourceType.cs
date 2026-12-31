using MawMedia.Processing;

namespace MawMedia.UploadProcessor;

// what a file is, going by how it begins rather than by its name, which can say anything.  magick and ffmpeg read
// hundreds of formats, some of which fetch other files, and none but these get that far
sealed record SourceType(MediaType MediaType, string Extension)
{
    public const int HEADER_BYTES = 32;

    static readonly SourceType _jpeg = new(MediaType.Image, ".jpg");
    static readonly SourceType _png = new(MediaType.Image, ".png");
    static readonly SourceType _webp = new(MediaType.Image, ".webp");
    static readonly SourceType _heic = new(MediaType.Image, ".heic");
    static readonly SourceType _avif = new(MediaType.Image, ".avif");
    static readonly SourceType _mp4 = new(MediaType.Video, ".mp4");
    static readonly SourceType _mov = new(MediaType.Video, ".mov");

    public static SourceType? Detect(ReadOnlySpan<byte> header)
    {
        if (header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return _jpeg;
        }

        if (header.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return _png;
        }

        if (header.Length < 12)
        {
            return null;
        }

        if (header.StartsWith("RIFF"u8) && header[8..].StartsWith("WEBP"u8))
        {
            return _webp;
        }

        var box = header[4..8];

        // quicktime from before there was an ftyp
        if (box.SequenceEqual("moov"u8) || box.SequenceEqual("mdat"u8) || box.SequenceEqual("wide"u8) || box.SequenceEqual("free"u8) || box.SequenceEqual("skip"u8))
        {
            return _mov;
        }

        if (!box.SequenceEqual("ftyp"u8))
        {
            return null;
        }

        return System.Text.Encoding.ASCII.GetString(header[8..12]) switch
        {
            "avif" or "avis" => _avif,
            "heic" or "heix" or "heim" or "heis" or "hevc" or "hevx" or "mif1" or "msf1" => _heic,
            "qt  " => _mov,
            "isom" or "iso2" or "iso3" or "iso4" or "iso5" or "iso6" or "iso7" or "iso8" or "iso9" or "mp41" or "mp42" or "avc1" or "M4V " or "MSNV" or "dash" or "3gp4" or "3gp5" or "3gp6" or "XAVC" => _mp4,
            // raw files of some cameras, audio, and whatever else there is
            _ => null
        };
    }
}
