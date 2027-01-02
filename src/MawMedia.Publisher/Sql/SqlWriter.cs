using System.Globalization;
using System.Text.Json;
using MawMedia.Processing;
using MawMedia.Publisher.Models;

namespace MawMedia.Publisher.Sql;

sealed class SqlWriter
{
    static readonly Guid ADMIN_ID = new("0199f6b6-7c04-7e7f-9236-1c609d90086c");
    static readonly Guid MEDIA_TYPE_ID_PHOTO = new("01964f94-fa50-7846-b2e6-26d4609cc972");
    static readonly Guid MEDIA_TYPE_ID_VIDEO = new("01964f94-fa51-705b-b0e2-b4c668ac6fab");
    static readonly Guid MEDIA_TYPE_ID_VIDEO_POSTER = new("01964f94-fa51-705b-b0e2-b4c668ac6fcd");
    static readonly DateTime NOW = DateTime.Now;

    public async Task GenerateSql(Category category)
    {
        if (File.Exists(category.SqlFile))
        {
            File.Move(category.SqlFile, $"{category.SqlFile}.old");
        }

        using var sw = new StreamWriter(category.SqlFile);

        await WritePreamble(sw);
        await WriteCategory(sw, category);
        await WriteCategoryGroups(sw, category);
        await WriteMedia(sw, category);
        await WriteCategoryMedia(sw, category);
        await WriteRefreshMaterializedViews(sw);
        await WritePostscript(sw);
    }

    // where the originals are on aws.  by itself, as it is only known once they are, which is long after the rest
    // was imported
    public async Task GenerateArchiveSql(Category category, IEnumerable<ArchivedFile> archived)
    {
        using var sw = new StreamWriter(category.ArchiveSqlFile);

        await WritePreamble(sw);

        foreach (var file in archived)
        {
            await sw.WriteLineAsync(
                $"""
                IF NOT media.set_media_archived({SqlAsString(file.MediaId)}, {SqlString(file.Key)}, NULL) THEN
                    RAISE EXCEPTION 'media % is not there, or was archived before', {SqlAsString(file.MediaId)};
                END IF;

                """
            );
        }

        await WritePostscript(sw);
    }

    static async Task WriteCategory(StreamWriter writer, Category category)
    {
        await writer.WriteLineAsync(
            $"""
                INSERT INTO media.category (
                    id,
                    name,
                    slug,
                    effective_date,
                    created,
                    created_by,
                    modified,
                    modified_by
                ) VALUES (
                    {SqlAsString(category.Id)},
                    {SqlString(category.Name)},
                    {SqlString(category.Slug)},
                    {SqlDate(category.EffectiveDate)},
                    {SqlDate(NOW)},
                    {SqlAsString(ADMIN_ID)},
                    {SqlDate(NOW)},
                    {SqlAsString(ADMIN_ID)}
                );

                """
        );
    }

    // groups are named on the command line, and only the site's own - those without an
    // owner - can be found by name: people can have groups called the same thing
    static async Task WriteCategoryGroups(StreamWriter writer, Category category)
    {
        foreach (var group in category.Groups)
        {
            await writer.WriteLineAsync(
                $"""
                INSERT INTO media.category_group (
                    category_id,
                    group_id,
                    created,
                    created_by
                ) VALUES (
                    {SqlAsString(category.Id)},
                    (SELECT id FROM media.group WHERE name = {SqlString(group)} AND owner_id IS NULL),
                    {SqlDate(NOW)},
                    {SqlAsString(ADMIN_ID)}
                );

                """);
        }
    }

    static async Task WriteMedia(StreamWriter writer, Category category)
    {
        foreach (var media in category.Media)
        {
            await writer.WriteLineAsync(
                $"""
                INSERT INTO media.media (
                    id,
                    type_id,
                    created,
                    created_by,
                    modified,
                    modified_by,
                    duration,
                    metadata
                ) VALUES (
                    {SqlAsString(media.Id)},
                    {SqlMediaType(media.MediaType)},
                    {SqlInstant(media.CreateDate)},
                    {SqlAsString(ADMIN_ID)},
                    {SqlDate(NOW)},
                    {SqlAsString(ADMIN_ID)},
                    {SqlNonString(media.VideoDuration)},
                    {SqlJson(media.Exif?.Json)}
                );

                """);

            await WriteMediaFiles(writer, media);
        }
    }

    static async Task WriteMediaFiles(StreamWriter writer, MediaFile media)
    {
        foreach (var file in media.Files)
        {
            await writer.WriteLineAsync(
                $"""
                INSERT INTO media.file (
                    id,
                    media_id,
                    type_id,
                    scale_id,
                    width,
                    height,
                    bytes,
                    path
                ) VALUES (
                    {SqlAsString(file.Id)},
                    {SqlAsString(media.Id)},
                    {SqlFileMediaType(media.MediaType, file.Scale.IsPoster)},
                    (SELECT id FROM media.scale WHERE code = '{file.Scale.Code}'),
                    {SqlNonString(file.Width)},
                    {SqlNonString(file.Height)},
                    {SqlNonString(file.Bytes)},
                    {SqlString(file.Path)}
                );

                """);
        }
    }

    static async Task WriteCategoryMedia(StreamWriter writer, Category category)
    {
        // the first media is the teaser, unless the category already has one.  it never does as written, as the
        // category is created above - but this file is sometimes edited to add media to an existing category, and a
        // second teaser would make the category show up twice (maw-media allows only one per category)
        var isTeaser =
            $"NOT EXISTS (SELECT 1 FROM media.category_media WHERE category_id = {SqlAsString(category.Id)} AND is_teaser)";

        foreach (var media in category.Media)
        {
            await writer.WriteLineAsync(
                $"""
                INSERT INTO media.category_media (
                    category_id,
                    media_id,
                    slug,
                    is_teaser,
                    created,
                    created_by,
                    modified,
                    modified_by
                ) VALUES (
                    {SqlAsString(category.Id)},
                    {SqlAsString(media.Id)},
                    {SqlAsString(media.Slug)},
                    {isTeaser},
                    {SqlDate(NOW)},
                    {SqlAsString(ADMIN_ID)},
                    {SqlDate(NOW)},
                    {SqlAsString(ADMIN_ID)}
                );

                """);

            isTeaser = "false";
        }
    }

    static async Task WriteRefreshMaterializedViews(StreamWriter writer)
    {
        await writer.WriteLineAsync(
            """
            REFRESH MATERIALIZED VIEW media.category_search;

            """
        );
    }

    static async Task WritePreamble(StreamWriter writer)
    {
        await writer.WriteLineAsync(
            """
            DO
            $$
            BEGIN

            """
        );
    }

    static async Task WritePostscript(StreamWriter writer)
    {
        await writer.WriteLineAsync(
            """
            END
            $$

            """
        );
    }

    static string SqlAsString<T>(T val) => val switch
    {
        null => "NULL",
        _ => $"'{val}'"
    };

    static string SqlString(string? val) => val switch
    {
        null => "NULL",
        "" => "NULL",
        _ => $"'{val.Replace("'", "''")}'"
    };

    static string SqlDate(DateTime? val) => val switch
    {
        null => "NULL",
        _ => string.Create(CultureInfo.InvariantCulture, $"'{val.Value:yyyy-MM-dd HH:mm:ss}'")
    };

    // an instant, in utc w/ its offset spelled out, so the database stores it the same whatever its session time
    // zone.  microseconds are what a timestamptz keeps, and sub-seconds order a burst within one second.
    internal static string SqlInstant(DateTimeOffset val) =>
        string.Create(CultureInfo.InvariantCulture, $"'{val.UtcDateTime:yyyy-MM-dd HH:mm:ss.ffffff}+00'");

    static string SqlMediaType(MediaType? val) => val switch
    {
        MediaType.Image => SqlAsString(MEDIA_TYPE_ID_PHOTO),
        MediaType.Video => SqlAsString(MEDIA_TYPE_ID_VIDEO),
        _ => "NULL"
    };

    static string SqlFileMediaType(MediaType? val, bool isPoster)
    {
        return isPoster
            ? SqlAsString(MEDIA_TYPE_ID_VIDEO_POSTER)
            : SqlMediaType(val);
    }

    // invariant culture so numbers are always written w/ a '.' decimal separator, regardless of the system locale
    static string SqlNonString<T>(T val) => val switch
    {
        null => "NULL",
        _ => string.Create(CultureInfo.InvariantCulture, $"{val}")
    };

    static string SqlGpsCoord(decimal? val) => val switch
    {
        null => "NULL",
        _ => string.Create(CultureInfo.InvariantCulture, $"{val:F6}")
    };

    static string SqlJson(JsonElement? json) => json switch
    {
        null => "NULL",
        _ => $"'{json.Value.ToString().Replace("'", "''")}'::jsonb"
    };
}
