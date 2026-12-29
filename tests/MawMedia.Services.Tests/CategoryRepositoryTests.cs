using Dapper;
using MawMedia.Services.Abstractions;
using MawMedia.Services.Tests.Models;
using Microsoft.Extensions.Logging.Testing;
using NodaTime;
using Npgsql;

namespace MawMedia.Services.Tests;

public class CategoryRepositoryTests
{
    const string BASE_URL = "https://media.example.com/";

    readonly TestFixture _fixture;

    public CategoryRepositoryTests(TestFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);

        _fixture = fixture;
    }

    public static TheoryData<Guid, int> GetYearsData => new()
    {
        { Guid.CreateVersion7(),  0 },
        { Constants.USER_JOHNDOE, 1 }
    };

    [Theory]
    [MemberData(nameof(GetYearsData))]
    public async Task GetYears(Guid userId, int expectedCount)
    {
        var repo = GetRepo();

        var years = await repo.GetCategoryYears(userId, TestContext.Current.CancellationToken);

        Assert.NotNull(years);
        Assert.Equal(expectedCount, years.Count());
    }

    // apart from the others, as what other classes make over http stays, and admins see all of it:
    // so what is seeded has to be there, and may not be alone
    [Fact]
    public async Task AnAdminGetsEveryYearAndCategory()
    {
        var repo = GetRepo();
        DbCategory[] seeded = [Constants.CATEGORY_NATURE, Constants.CATEGORY_TRAVEL];

        var years = await repo.GetCategoryYears(Constants.USER_ADMIN, TestContext.Current.CancellationToken);
        var cats = await repo.GetCategories(Constants.USER_ADMIN, BASE_URL, token: TestContext.Current.CancellationToken);

        Assert.All(seeded, s => Assert.Single(years, y => y == s.EffectiveDate.Year));
        Assert.All(seeded, s => Assert.Single(cats, c => c.Id == s.Id));
    }

    public static TheoryData<Guid, int, IEnumerable<Guid>> GetCategoriesData => new()
    {
        { Guid.CreateVersion7(),  0, [] },
        { Constants.USER_JOHNDOE, 1, [Constants.CATEGORY_TRAVEL.Id] }
    };

    [Theory]
    [MemberData(nameof(GetCategoriesData))]
    public async Task GetCategories(Guid userId, int expectedCount, IEnumerable<Guid> expectedIds)
    {
        var repo = GetRepo();

        var cats = await repo.GetCategories(userId, BASE_URL, token: TestContext.Current.CancellationToken);

        Assert.NotNull(cats);
        Assert.Equal(expectedCount, cats.Count());
        Assert.All(expectedIds, id => Assert.Contains(id, cats.Select(c => c.Id)));
    }

    public static TheoryData<Guid, short, int, IEnumerable<Guid>> GetCategoriesByYearData => new()
    {
        { Guid.CreateVersion7(),  2022, 0, [] },
        { Constants.USER_ADMIN,   2022, 1, [Constants.CATEGORY_NATURE.Id] },
        { Constants.USER_JOHNDOE, 2022, 0, [] }
    };

    [Theory]
    [MemberData(nameof(GetCategoriesByYearData))]
    public async Task GetCategoriesByYear(Guid userId, short year, int expectedCount, IEnumerable<Guid> expectedIds)
    {
        var repo = GetRepo();

        var cats = await repo.GetCategories(userId, BASE_URL, year, TestContext.Current.CancellationToken);

        Assert.NotNull(cats);
        Assert.Equal(expectedCount, cats.Count());
        Assert.All(expectedIds, id => Assert.Contains(id, cats.Select(c => c.Id)));
    }

    public static TheoryData<Guid, Guid, DbCategory?> GetCategoryData => new()
    {
        { Guid.CreateVersion7(),  Guid.CreateVersion7(),        null },
        { Guid.CreateVersion7(),  Constants.CATEGORY_NATURE.Id, null },
        { Constants.USER_ADMIN,   Guid.CreateVersion7(),        null },
        { Constants.USER_ADMIN,   Constants.CATEGORY_NATURE.Id, Constants.CATEGORY_NATURE },
        { Constants.USER_JOHNDOE, Constants.CATEGORY_NATURE.Id, null }
    };

    [Theory]
    [MemberData(nameof(GetCategoryData))]
    public async Task GetCategory(Guid userId, Guid categoryId, DbCategory? expected)
    {
        var repo = GetRepo();

        var cat = await repo.GetCategory(userId, categoryId, BASE_URL, TestContext.Current.CancellationToken);

        if (expected == null)
        {
            Assert.Null(cat);
        }
        else
        {
            Assert.NotNull(cat);
            Assert.Equal(expected.Id, cat.Id);
            Assert.Equal(expected.Name, cat.Name);
            Assert.Equal(expected.EffectiveDate, cat.EffectiveDate);
            Assert.True(Duration.FromMilliseconds(1) > (expected.Modified - cat.Modified));
        }
    }

    public static TheoryData<Guid, Guid, int> GetCategoryMediaData => new()
    {
        { Guid.CreateVersion7(),  Guid.CreateVersion7(),        0 },
        { Guid.CreateVersion7(),  Constants.CATEGORY_NATURE.Id, 0 },
        { Constants.USER_ADMIN,   Guid.CreateVersion7(),        0 },
        { Constants.USER_ADMIN,   Constants.CATEGORY_NATURE.Id, 2 },
        // travel also carries the two Boston place fixtures now
        { Constants.USER_ADMIN,   Constants.CATEGORY_TRAVEL.Id, 3 },
        // MEDIA_FOOD_1 still has no files so is still not returned; the London
        // place fixture beside it does have one
        { Constants.USER_ADMIN,   Constants.CATEGORY_FOOD.Id,   1 },
        { Constants.USER_JOHNDOE, Constants.CATEGORY_NATURE.Id, 0 },
        { Constants.USER_JOHNDOE, Constants.CATEGORY_TRAVEL.Id, 3 },
        { Constants.USER_JOHNDOE, Constants.CATEGORY_FOOD.Id,   0 },
    };

    [Theory]
    [MemberData(nameof(GetCategoryMediaData))]
    public async Task GetCategoryMedia(Guid userId, Guid categoryId, int expectedCount)
    {
        var repo = GetRepo();

        var media = await repo.GetCategoryMedia(userId, "http://example.com", categoryId, TestContext.Current.CancellationToken);

        Assert.NotNull(media);
        Assert.Equal(expectedCount, media.Count());
    }

    public static TheoryData<Guid, Guid, Guid, bool> UpdateCategoryTeaserData => new()
    {
        { Guid.CreateVersion7(),  Guid.CreateVersion7(),        Constants.MEDIA_NATURE_2.Id, true  },
        { Guid.CreateVersion7(),  Constants.CATEGORY_NATURE.Id, Constants.MEDIA_NATURE_2.Id, true  },
        { Constants.USER_ADMIN,   Guid.CreateVersion7(),        Constants.MEDIA_NATURE_2.Id, true  },
        { Constants.USER_ADMIN,   Constants.CATEGORY_NATURE.Id, Constants.MEDIA_NATURE_2.Id, false },
        { Constants.USER_JOHNDOE, Constants.CATEGORY_NATURE.Id, Constants.MEDIA_NATURE_2.Id, true  }, // no access to category
        { Constants.USER_JOHNDOE, Constants.CATEGORY_TRAVEL.Id, Constants.MEDIA_TRAVEL_1.Id, true  }, // not category owner
    };

    [Theory]
    [MemberData(nameof(UpdateCategoryTeaserData))]
    public async Task UpdateCategoryTeaser(Guid userId, Guid categoryId, Guid mediaId, bool shouldFail)
    {
        var repo = GetRepo();

        var token = TestContext.Current.CancellationToken;
        var outcome = await repo.SetTeaserMedia(userId, categoryId, mediaId, token);

        if (shouldFail)
        {
            Assert.Equal(CategoryTeaserOutcome.NotFound, outcome);
        }
        else
        {
            var updatedCategory = await repo.GetCategory(userId, categoryId, BASE_URL, token);

            Assert.NotNull(updatedCategory);
            Assert.Equal(Constants.CATEGORY_NATURE.Id, updatedCategory.Id);
            Assert.Equal(Constants.MEDIA_NATURE_2.Id, updatedCategory.Teaser.Id);
        }
    }

    [Fact]
    public async Task UpdateCategoryTeaser_Then_ObserveChanges()
    {
        var repo = GetRepo();
        var startOfTest = Instant.FromDateTimeUtc(DateTime.UtcNow.AddSeconds(-5));

        var token = TestContext.Current.CancellationToken;
        var outcome = await repo.SetTeaserMedia(Constants.USER_ADMIN, Constants.CATEGORY_NATURE.Id, Constants.MEDIA_NATURE_2.Id, token);

        Assert.Equal(CategoryTeaserOutcome.Ok, outcome);

        var updatedCategory = await repo.GetCategory(Constants.USER_ADMIN, Constants.CATEGORY_NATURE.Id, BASE_URL, token);

        Assert.NotNull(updatedCategory);
        Assert.Equal(Constants.CATEGORY_NATURE.Id, updatedCategory.Id);
        Assert.Equal(Constants.MEDIA_NATURE_2.Id, updatedCategory.Teaser.Id);

        var updates = await repo.GetCategoryUpdates(Constants.USER_ADMIN, startOfTest, BASE_URL, token);

        Assert.NotNull(updates);
        Assert.NotEmpty(updates);
        Assert.Contains(updates, x => x.Teaser.Id == Constants.MEDIA_NATURE_2.Id);
    }

    // listings join on the teaser, so a second one would return the category twice.  added
    // as the publisher would, and rolled back whatever the outcome
    [Fact]
    public async Task ACategoryCannotHaveTwoTeasers()
    {
        await using var conn = _fixture.SetupDataSource.CreateConnection();
        await conn.OpenAsync(TestContext.Current.CancellationToken);
        await using var tx = await conn.BeginTransactionAsync(TestContext.Current.CancellationToken);

        var ex = await Assert.ThrowsAsync<PostgresException>(() => conn.ExecuteAsync(
            "UPDATE media.category_media SET is_teaser = TRUE WHERE category_id = @id",
            new { id = Constants.CATEGORY_NATURE.Id },
            tx));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, ex.SqlState);
        Assert.Equal("uq_media_category_media$category_id$teaser", ex.ConstraintName);
    }

    public static TheoryData<Guid, Guid, bool, bool> FavoriteCategoryData => new()
    {
        { Guid.CreateVersion7(), Guid.CreateVersion7(),        true,  true  },
        { Guid.CreateVersion7(), Guid.CreateVersion7(),        true,  false },
        { Guid.CreateVersion7(), Constants.CATEGORY_NATURE.Id, true,  true  },
        { Guid.CreateVersion7(), Constants.CATEGORY_NATURE.Id, true,  false },
        { Constants.USER_ADMIN,  Guid.CreateVersion7(),        true,  true  },
        { Constants.USER_ADMIN,  Guid.CreateVersion7(),        true,  false },
        { Constants.USER_ADMIN,  Constants.CATEGORY_NATURE.Id, false, true  },
        { Constants.USER_ADMIN,  Constants.CATEGORY_NATURE.Id, false, false }
    };

    [Theory]
    [MemberData(nameof(FavoriteCategoryData))]
    public async Task FavoriteCategory(Guid userId, Guid categoryId, bool shouldFail, bool doFavorite)
    {
        var repo = GetRepo();

        var token = TestContext.Current.CancellationToken;
        var success = await repo.SetIsFavorite(userId, categoryId, doFavorite, token);

        if (shouldFail)
        {
            Assert.False(success);
        }
        else
        {
            Assert.True(success);

            var updatedCategory = await repo.GetCategory(userId, categoryId, BASE_URL, token);

            Assert.NotNull(updatedCategory);
            Assert.Equal(Constants.CATEGORY_NATURE.Id, updatedCategory.Id);
            Assert.Equal(doFavorite, updatedCategory.IsFavorite);
        }
    }

    public static TheoryData<Guid, Guid, int> GetCategoryMediaGpsData => new()
    {
        { Guid.CreateVersion7(),  Guid.CreateVersion7(),        0 },
        { Guid.CreateVersion7(),  Constants.CATEGORY_NATURE.Id, 0 },
        { Constants.USER_ADMIN,   Guid.CreateVersion7(),        0 },
        { Constants.USER_ADMIN,   Constants.CATEGORY_NATURE.Id, 2 },
        { Constants.USER_JOHNDOE, Constants.CATEGORY_NATURE.Id, 0 }
    };

    [Theory]
    [MemberData(nameof(GetCategoryMediaGpsData))]
    public async Task GetCategoryMediaGps(Guid userId, Guid categoryId, int expectedCount)
    {
        var repo = GetRepo();

        var gps = await repo.GetCategoryMediaGps(userId, categoryId, TestContext.Current.CancellationToken);

        Assert.NotNull(gps);
        Assert.Equal(expectedCount, gps.Count());
    }

    public static TheoryData<Guid, string, IEnumerable<Guid>> SearchCategoriesData => new()
    {
        { Guid.CreateVersion7(),  "Nature", [] },
        { Constants.USER_ADMIN,   "Nature", [Constants.CATEGORY_NATURE.Id] },
        { Constants.USER_JOHNDOE, "Nature", [] },

        // people are in the index too.  "Shared Person" appears in both
        // categories, so the admin finds both and the friend finds only the one
        // GROUP_FRIEND reaches - the search vector is not user scoped, but
        // media.user_category still is.
        { Constants.USER_ADMIN,   "Shared",  [Constants.CATEGORY_NATURE.Id, Constants.CATEGORY_TRAVEL.Id] },
        { Constants.USER_JOHNDOE, "Shared",  [Constants.CATEGORY_TRAVEL.Id] },

        // "Private Person" is only in the nature category, so the friend finding
        // nothing is the access rule holding rather than the name being absent
        { Constants.USER_ADMIN,   "Private", [Constants.CATEGORY_NATURE.Id] },
        { Constants.USER_JOHNDOE, "Private", [] },

        // a word not yet finished still finds what the whole word would
        { Constants.USER_ADMIN,   "Natu",    [Constants.CATEGORY_NATURE.Id] },
        { Constants.USER_ADMIN,   "natu priv", [Constants.CATEGORY_NATURE.Id] },
        { Constants.USER_JOHNDOE, "Trav",    [Constants.CATEGORY_TRAVEL.Id] },

        // the year narrows a search - nature is 2022, travel 2023.  paired with
        // a name, because other tests add categories of their own to some years.
        { Constants.USER_ADMIN,   "Nature 2022", [Constants.CATEGORY_NATURE.Id] },
        { Constants.USER_ADMIN,   "Nature 2023", [] },
        { Constants.USER_JOHNDOE, "Travel 2023", [Constants.CATEGORY_TRAVEL.Id] },

        // every word still has to match, the prefix only widens each one
        { Constants.USER_ADMIN,   "Natu Trav", [] },

        // nothing searchable typed: an empty answer rather than an error
        { Constants.USER_ADMIN,   "the",     [] },
        { Constants.USER_ADMIN,   "' & | !:* (",  [] },
        { Constants.USER_ADMIN,   "   ",     [] }
    };

    public static TheoryData<string, string?> BuildSearchQueryData => new()
    {
        { "alyss",           "'alyss' | 'alyss':*" },

        // the english form of a whole word is kept, so stemming still applies
        { "Birthdays",       "'birthday' | 'birthdays':*" },
        { "alyss beach",     "( 'alyss' | 'alyss':* ) & ( 'beach' | 'beach':* )" },

        // too short to go on: whole words only.  the nickname synonyms still
        // apply, from maw_media_xsyn.rules
        { "ed",              "'ed' & 'cowfoo' & 'cow' & 'foo'" },

        // stop words are dropped rather than required
        { "the beach",       "'beach' | 'beach':*" },

        // a hyphenated word is matched by its parts, each by the same rules
        { "x-ray",           "'x' & ( 'ray' | 'ray':* )" },

        // what is typed never reaches the tsquery parser as syntax
        { "o'brien",         "'o' & ( 'brien' | 'brien':* )" },
        { "nat:* | !x & y",  "( 'nat' | 'nat':* ) & 'x' & 'y'" },
        { "beach Beach",     "'beach' | 'beach':*" },

        { "2019",            "'2019' | '2019':*" },
        { "the",             null },
        { "!&|",             null },
        { "",                null }
    };

    // asserted on the query itself, through the service account, so the grant is
    // covered as well as the shape
    [Theory]
    [MemberData(nameof(BuildSearchQueryData))]
    public async Task BuildSearchQuery(string searchTerm, string? expected)
    {
        using var conn = _fixture.DataSource.CreateConnection();

        var query = await conn.ExecuteScalarAsync<string?>(
            "SELECT media.build_search_query(@searchTerm)::TEXT;",
            new { searchTerm });

        Assert.Equal(expected, query);
    }

    [Theory]
    [MemberData(nameof(SearchCategoriesData))]
    public async Task SearchCategories(Guid userId, string searchTerm, IEnumerable<Guid> expectedIds)
    {
        var repo = GetRepo();

        var result = await repo.Search(userId, BASE_URL, searchTerm, 0, 100, token: TestContext.Current.CancellationToken);

        Assert.NotNull(result);
        Assert.Equal(expectedIds.Count(), result.Results.Count());
        Assert.All(expectedIds, id => Assert.Contains(id, result.Results.Select(c => c.Id)));
    }

    [Fact]
    public async Task PersonNamesAreIndexedBelowCategoryNames()
    {
        // asserted against the weight itself rather than through a contrived
        // pair of categories: a person's name must land in B, the tier under the
        // category name, so a category *named* for someone outranks one that
        // merely contains them
        Assert.True(await Matches("shared:B"));
        Assert.False(await Matches("shared:A"));

        // and the category name is still an A, so the two have not swapped
        Assert.True(await Matches("nature:A"));

        // the year is in the vector, at the lowest weight
        Assert.True(await Matches("2022:D"));
    }

    async Task<bool> Matches(string weightedQuery)
    {
        using var conn = _fixture.DataSource.CreateConnection();

        return await conn.ExecuteScalarAsync<bool>(
            """
            SELECT EXISTS (
                SELECT 1
                FROM media.category_search
                WHERE search_vector @@ TO_TSQUERY('english', @weightedQuery)
            );
            """,
            new { weightedQuery }
        );
    }

    CategoryRepository GetRepo()
    {
        return new CategoryRepository(
            new FakeLogger<CategoryRepository>(),
            _fixture.DataSource.CreateConnection(),
            new FakeHybridCache(),
            new AssetPathBuilder(), new FakeSearchRefresher()
        );
    }
}
