using Dapper;
using MawMedia.Services;
using Microsoft.Extensions.Logging.Testing;

namespace MawMedia.Services.Tests;

// a category's media in the order they were captured, and in file name order
// where that is a tie - the frames of a burst can share a capture time.
//
// a private user and category, as MediaTypeFilterTests builds, so nothing here
// moves another test's answer.  the media are inserted out of order, so a
// result that merely followed the table would not pass.
public class CategoryMediaOrderTests
{
    const string BASE_URL = "https://example.com";

    readonly TestFixture _fixture;

    public CategoryMediaOrderTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    [Fact]
    public async Task CategoryMediaAreInCaptureOrderThenSlugOrder()
    {
        var (user, category) = await Create();

        var media = await new CategoryRepository(
                new FakeLogger<CategoryRepository>(),
                _fixture.DataSource.CreateConnection(),
                new FakeHybridCache(),
                new AssetPathBuilder(), new FakeSearchRefresher())
            .GetCategoryMedia(user, BASE_URL, category, TestContext.Current.CancellationToken);

        Assert.Equal(["dsc-0001", "dsc-0002", "dsc-0003", "dsc-0004"], media.Select(m => m.Slug));
    }

    async Task<(Guid User, Guid Category)> Create()
    {
        // the random tail of a v7 guid, for the reason PlaceAdminTests gives
        var tag = "order" + Guid.CreateVersion7().ToString("N")[^8..];
        var user = Guid.CreateVersion7();
        var category = Guid.CreateVersion7();
        var media = Enumerable.Range(0, 4).Select(_ => Guid.CreateVersion7()).ToArray();

        await using var conn = _fixture.SetupDataSource.CreateConnection();

        // dsc-0001 a second before the rest; dsc-0002 to dsc-0004 one burst, all in
        // the same instant, and inserted last first
        await conn.ExecuteAsync(
            """
            INSERT INTO media.user (id, created, modified, name, email)
            VALUES (@user, NOW(), NOW(), @tag, @tag || '@example.test');

            INSERT INTO media.group (id, name, created, created_by)
            VALUES (@group, @tag || '-reader', NOW(), @createdBy);

            INSERT INTO media.user_group (user_id, group_id, created, created_by)
            VALUES (@user, @group, NOW(), @createdBy);

            INSERT INTO media.category (id, name, slug, effective_date, created, created_by, modified, modified_by)
            VALUES (@category, @tag, @tag, '2001-01-01', NOW(), @createdBy, NOW(), @createdBy);

            INSERT INTO media.category_group (category_id, group_id, created, created_by)
            VALUES (@category, @group, NOW(), @createdBy);

            INSERT INTO media.media (id, type_id, location_id, created, created_by, modified, modified_by) VALUES
                (@m4, @typePhoto, @location, '2026-12-08 02:21:00+00', @createdBy, NOW(), @createdBy),
                (@m3, @typePhoto, @location, '2026-12-08 02:21:00+00', @createdBy, NOW(), @createdBy),
                (@m2, @typePhoto, @location, '2026-12-08 02:21:00+00', @createdBy, NOW(), @createdBy),
                (@m1, @typePhoto, @location, '2026-12-08 02:20:59+00', @createdBy, NOW(), @createdBy);

            INSERT INTO media.category_media (category_id, media_id, slug, is_teaser, created, created_by, modified, modified_by) VALUES
                (@category, @m4, 'dsc-0004', false, NOW(), @createdBy, NOW(), @createdBy),
                (@category, @m3, 'dsc-0003', false, NOW(), @createdBy, NOW(), @createdBy),
                (@category, @m2, 'dsc-0002', false, NOW(), @createdBy, NOW(), @createdBy),
                (@category, @m1, 'dsc-0001', true,  NOW(), @createdBy, NOW(), @createdBy);

            INSERT INTO media.file (id, media_id, type_id, scale_id, width, height, bytes, path) VALUES
                (gen_random_uuid(), @m4, @typePhoto, @scale, 320, 240, 1, '/assets/' || @tag || '/dsc-0004.avif'),
                (gen_random_uuid(), @m3, @typePhoto, @scale, 320, 240, 1, '/assets/' || @tag || '/dsc-0003.avif'),
                (gen_random_uuid(), @m2, @typePhoto, @scale, 320, 240, 1, '/assets/' || @tag || '/dsc-0002.avif'),
                (gen_random_uuid(), @m1, @typePhoto, @scale, 320, 240, 1, '/assets/' || @tag || '/dsc-0001.avif');
            """,
            new
            {
                tag,
                user,
                category,
                m1 = media[0],
                m2 = media[1],
                m3 = media[2],
                m4 = media[3],
                group = Guid.CreateVersion7(),
                createdBy = Constants.USER_ADMIN,
                location = Constants.LOCATION_MA.Id,
                typePhoto = Constants.TYPE_PHOTO,
                scale = Constants.SCALE_QVG_FILL
            });

        return (user, category);
    }
}
