using MawMedia.Processing;
using MawMedia.Processing.Scale;
using MawMedia.Publisher.Archive;
using MawMedia.Publisher.Models;
using MawMedia.Publisher.Sql;

namespace MawMedia.Publisher.Tests;

public class SqlWriterTests
{
    // the sql is sometimes edited to add media to an existing category, which already has its teaser
    [Fact]
    public async Task GenerateSql_MakesTheFirstMediaTheTeaserOnlyWhenTheCategoryHasNone()
    {
        var dir = Directory.CreateTempSubdirectory("mmp-sql-");

        try
        {
            var category = new Category("Test", dir.FullName, new DateTime(2026, 7, 4), "admin", "/local", "/remote", "server", "user", "key")
            {
                Media = [
                    new MediaFile("a.jpg", MediaType.Image),
                    new MediaFile("b.jpg", MediaType.Image),
                    new MediaFile("c.jpg", MediaType.Image)
                ]
            };

            await new SqlWriter().GenerateSql(category);

            var teasers = (await File.ReadAllTextAsync(category.SqlFile, TestContext.Current.CancellationToken))
                .Split("INSERT INTO media.category_media")
                .Skip(1)
                // the values: category id, media id, slug, is_teaser
                .Select(x => x.Split("VALUES (")[1].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[3])
                .ToArray();

            Assert.Equal(
                [
                    $"NOT EXISTS (SELECT 1 FROM media.category_media WHERE category_id = '{category.Id}' AND is_teaser),",
                    "false,",
                    "false,"
                ],
                teasers
            );
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // somebody can have a group of their own with the same name as one of the site's
    [Fact]
    public async Task GenerateSql_SharesTheCategoryWithTheSitesGroupsOnly()
    {
        var dir = Directory.CreateTempSubdirectory("mmp-sql-");

        try
        {
            var category = new Category("Test", dir.FullName, new DateTime(2026, 7, 4), "admin friend", "/local", "/remote", "server", "user", "key");

            await new SqlWriter().GenerateSql(category);

            var groups = (await File.ReadAllTextAsync(category.SqlFile, TestContext.Current.CancellationToken))
                .Split("INSERT INTO media.category_group")
                .Skip(1)
                // the values: category id, group id
                .Select(x => x.Split("VALUES (")[1].Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[1])
                .ToArray();

            Assert.Equal(
                [
                    "(SELECT id FROM media.group WHERE name = 'admin' AND owner_id IS NULL),",
                    "(SELECT id FROM media.group WHERE name = 'friend' AND owner_id IS NULL),"
                ],
                groups
            );
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }

    // as the src file is called on the web, which is how those sent before this was noted can be found
    [Fact]
    public async Task GenerateArchiveSql_SaysWhereEachOriginalIs()
    {
        var root = Directory.CreateTempSubdirectory("mmp-sql-");

        try
        {
            var category = new Category("Test", "/photos/ann's hike", new DateTime(2026, 7, 4), "admin", root.FullName, "/remote", "server", "user", "key");
            var media = new MediaFile("/photos/ann's hike/a.NEF", MediaType.Image);
            var key = AwsS3Archiver.BuildKey(category, media.OriginalFilepath);

            Assert.Equal("2026/ann's hike/a.NEF", key);
            Assert.Equal("/assets/2026/ann's hike/src/a.NEF", category.BuildMediaFilePath(ScaleSpec.Src, media.OriginalFilepath));

            Directory.CreateDirectory(category.LocalMediaPath);
            await new SqlWriter().GenerateArchiveSql(category, [new ArchivedFile(media.Id, key)]);

            Assert.Contains(
                $"media.set_media_archived('{media.Id}', '2026/ann''s hike/a.NEF', NULL)",
                await File.ReadAllTextAsync(category.ArchiveSqlFile, TestContext.Current.CancellationToken),
                StringComparison.Ordinal);
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("2026-12-08T02:21:00.30Z", "'2026-12-08 02:21:00.300000+00'")]
    [InlineData("2025-10-04T14:29:04.75-04:00", "'2025-10-04 18:29:04.750000+00'")]
    public void SqlInstant_IsUtcWithItsOffset(string instant, string expected)
    {
        Assert.Equal(expected, SqlWriter.SqlInstant(DateTimeOffset.Parse(instant)));
    }
}
