using System.Buffers.Binary;
using System.Globalization;

namespace MawMedia.Services;

// the folder something goes in by the day it came, such as 2027/2027-01-01, so that no folder has to hold
// thousands, and somebody looking on the disk finds it.
//
// the day is read from the id, which begins with when it was made (uuid v7).  so a file is found by its id
// alone, and never has to move.  in utc for that reason as well: a day that went by a time zone would be
// another one if that were ever changed.  what is sent in the evening in america is under the day after
public static class DateFolder
{
    public static string For(Guid id)
    {
        if (id.Version != 7)
        {
            throw new ArgumentException($"{id} does not say when it was made: it is no uuid v7.", nameof(id));
        }

        Span<byte> bytes = stackalloc byte[16];

        id.TryWriteBytes(bytes, bigEndian: true, out _);

        // the first 48 bits are milliseconds since 1970
        var made = DateTimeOffset.FromUnixTimeMilliseconds((long)(BinaryPrimitives.ReadUInt64BigEndian(bytes) >> 16));

        return made.ToString("yyyy'/'yyyy-MM-dd", CultureInfo.InvariantCulture);
    }
}
