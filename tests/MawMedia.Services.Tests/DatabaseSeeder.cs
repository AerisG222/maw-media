using Dapper;
using MawMedia.Services.Tests.Models;
using Npgsql;
using NpgsqlTypes;

namespace MawMedia.Services.Tests;

public class DatabaseSeeder
{
    readonly NpgsqlDataSource _dataSource;

    public DatabaseSeeder(NpgsqlDataSource dataSource)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        _dataSource = dataSource;
    }

    public async Task PopulateDatabase()
    {
        NpgsqlConnection? conn = null;
        NpgsqlTransaction? tran = null;

        try
        {
            conn = _dataSource.CreateConnection();
            await conn.OpenAsync();
            tran = await conn.BeginTransactionAsync();

            await PopulateData(conn);

            await tran.CommitAsync();
        }
        catch
        {
            if (tran != null)
            {
                await tran.RollbackAsync();
            }

            throw;
        }
        finally
        {
            if (tran != null)
            {
                await tran.DisposeAsync();
            }

            if (conn != null)
            {
                await conn.CloseAsync();
                await conn.DisposeAsync();
            }
        }
    }

    async Task PopulateData(NpgsqlConnection conn)
    {
        await PopulateUsers(conn);
        await PopulateExternalIdentities(conn);
        await PopulateGroups(conn);
        await PopulateUserGroups(conn);
        await PopulateUserRoles(conn);

        await PopulateLocations(conn);
        await PopulateCategories(conn);
        await PopulateCategoryGroups(conn);
        await PopulateMedia(conn);
        await PopulateCategoryMedia(conn);
        await PopulateFiles(conn);
        await PopulatePersonsAndFaces(conn);
        await PopulateComments(conn);
        await PopulateFavorites(conn);
        await PopulateCategoryFavorites(conn);

        // places are derived from the reverse geocode text on media.location, and
        // the deploy's own pass runs long before these fixtures exist - so derive
        // them here, after the locations are in.  the function is idempotent, so
        // this is the same call the deploy makes rather than a test-only path.
        await DerivePlaces(conn);

        await RefreshMaterializedViews(conn);
    }

    async Task PopulateGroups(NpgsqlConnection conn)
    {
        List<object> groups = [
            new {
                id = Constants.GROUP_ADMIN,
                name = "admin",
                created = DateTime.Now,
                created_by = Constants.USER_ADMIN
            },
            new {
                id = Constants.GROUP_FRIEND,
                name = "friend",
                created = DateTime.Now,
                created_by = Constants.USER_ADMIN
            },
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.group (id, name, created, created_by)
            VALUES
            (@id, @name, @created, @created_by);
            """,
            groups
        );
    }

    async Task PopulateUsers(NpgsqlConnection conn)
    {
        List<object> users = [
            new {
                id = Constants.USER_ADMIN,
                created = DateTime.Now,
                modified = DateTime.Now,
                name = "Admin",
                email = "admin@example.com",
                email_verified = true,
                given_name = "AdminGiven",
                surname = "AdminSurname"
            },
            new {
                id = Constants.USER_JOHNDOE,
                created = DateTime.Now,
                modified = DateTime.Now,
                name = "jdoe",
                email = "jdoe@example.com",
                email_verified = true,
                given_name = "John",
                surname = "Doe"
            }
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.user (id, created, modified, name, email, email_verified, given_name, surname)
            VALUES
            (@id, @created, @modified, @name, @email, @email_verified, @given_name, @surname);
            """,
            users
        );
    }

    async Task PopulateExternalIdentities(NpgsqlConnection conn)
    {
        List<object> externalIds = [
            new {
                external_id = Constants.EXTERNAL_ID_NOUSER,
                user_id = (Guid?) null,
                created = DateTime.Now,
                modified = DateTime.Now,
                name = "No User",
                email = "nouser@example.com",
                email_verified = true,
            },
            new {
                external_id = Constants.EXTERNAL_ID_USERADMIN,
                user_id = (Guid?)Constants.USER_ADMIN,
                created = DateTime.Now,
                modified = DateTime.Now,
                name = "Admin User",
                email = "adminuser@example.com",
                email_verified = true,
            },
            new {
                external_id = Constants.EXTERNAL_ID_JOHNDOE,
                user_id = (Guid?)Constants.USER_JOHNDOE,
                created = DateTime.Now,
                modified = DateTime.Now,
                name = "John Doe",
                email = "jdoe@example.com",
                email_verified = true,
            }
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.external_identity (external_id, user_id, created, modified, name, email, email_verified)
            VALUES
            (@external_id, @user_id, @created, @modified, @name, @email, @email_verified);
            """,
            externalIds
        );
    }

    async Task PopulateUserGroups(NpgsqlConnection conn)
    {
        var userGroups = Constants.UserGroups
            .Select(group => new
            {
                group.user_id,
                group.group_id,
                created = DateTime.Now,
                created_by = Constants.USER_ADMIN
            });

        await conn.ExecuteAsync(
            """
            INSERT INTO media.user_group (user_id, group_id, created, created_by)
            VALUES
            (@user_id, @group_id, @created, @created_by)
            """,
            userGroups
        );
    }

    // the deploy seeds the role, but there was nobody to give it to
    async Task PopulateUserRoles(NpgsqlConnection conn) =>
        await conn.ExecuteAsync(
            """
            INSERT INTO media.user_role (user_id, role_id, created, created_by)
            SELECT @user, r.id, NOW(), @user FROM media.role r WHERE r.name = 'admin';
            """,
            new { user = Constants.USER_ADMIN }
        );

    async Task PopulateCategories(NpgsqlConnection conn)
    {
        List<object> categories = [
            Constants.CATEGORY_NATURE,
            Constants.CATEGORY_TRAVEL,
            Constants.CATEGORY_FOOD
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.category (id, name, effective_date, created, created_by, modified, modified_by, slug)
            VALUES
            (@id, @name, @effectiveDate, @created, @createdBy, @modified, @modifiedBy, @slug);
            """,
            categories
        );
    }

    async Task PopulateCategoryGroups(NpgsqlConnection conn)
    {
        List<object> categoryGroups = [
            new {
                category_id = Constants.CATEGORY_NATURE.Id,
                group_id = Constants.GROUP_ADMIN,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN
            },
            new {
                category_id = Constants.CATEGORY_TRAVEL.Id,
                group_id = Constants.GROUP_ADMIN,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN
            },
            new {
                category_id = Constants.CATEGORY_TRAVEL.Id,
                group_id = Constants.GROUP_FRIEND,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN
            },
            new {
                category_id = Constants.CATEGORY_FOOD.Id,
                group_id = Constants.GROUP_ADMIN,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN
            }
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.category_group (category_id, group_id, created, created_by)
            VALUES
            (@category_id, @group_id, @created, @created_by);
            """,
            categoryGroups
        );
    }

    async Task PopulateCategoryFavorites(NpgsqlConnection conn)
    {
        List<object> favorites = [
            new {
                created_by = Constants.USER_JOHNDOE,
                category_id = Constants.CATEGORY_NATURE.Id,
                created = DateTime.UtcNow
            },
            // johndoe favourites the travel category itself while favouriting no
            // media inside it, which is what lets the person/clan category filter
            // prove it honours a category favourite on its own.  it has to be
            // johndoe: CategoryRepositoryTests.FavoriteCategory toggles admin's
            // category favourites in parallel, so admin's are never a stable
            // thing to assert on.
            new {
                created_by = Constants.USER_JOHNDOE,
                category_id = Constants.CATEGORY_TRAVEL.Id,
                created = DateTime.UtcNow
            }
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.category_favorite (created_by, category_id, created)
            VALUES
            (@created_by, @category_id, @created);
            """,
            favorites
        );
    }

    async Task PopulateMedia(NpgsqlConnection conn)
    {
        List<DbMedia> media = [
            Constants.MEDIA_NATURE_1,
            Constants.MEDIA_NATURE_2,
            Constants.MEDIA_TRAVEL_1,
            Constants.MEDIA_FOOD_1,
            Constants.MEDIA_PLACE_MA,
            Constants.MEDIA_PLACE_OVERRIDE,
            Constants.MEDIA_PLACE_UK,
        ];

        foreach (var m in media)
        {
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO media.media (id, type_id, location_id, location_override_id, created, created_by, modified, modified_by, metadata)
                VALUES
                ($1, $2, $3, $4, $5, $6, $7, $8, $9);
                """,
                conn);
            cmd.Parameters.Add(new() { Value = m.Id });
            cmd.Parameters.Add(new() { Value = m.TypeId });
            cmd.Parameters.Add(new() { Value = m.LocationId });
            cmd.Parameters.Add(new() { Value = (object?)m.LocationOverrideId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            cmd.Parameters.Add(new() { Value = m.Created });
            cmd.Parameters.Add(new() { Value = m.CreatedBy });
            cmd.Parameters.Add(new() { Value = m.Modified });
            cmd.Parameters.Add(new() { Value = m.ModifiedBy });
            cmd.Parameters.Add(new() { Value = m.Metadata });

            await cmd.ExecuteNonQueryAsync();
        }
    }

    async Task PopulateCategoryMedia(NpgsqlConnection conn)
    {
        List<object> categoryMedia = [
            new {
                category_id = Constants.CATEGORY_NATURE.Id,
                media_id = Constants.MEDIA_NATURE_1.Id,
                is_teaser = true,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN,
                modified = DateTime.UtcNow,
                modified_by = Constants.USER_ADMIN,
                slug = Constants.MEDIA_NATURE_1.Slug
            },
            new {
                category_id = Constants.CATEGORY_NATURE.Id,
                media_id = Constants.MEDIA_NATURE_2.Id,
                is_teaser = false,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN,
                modified = DateTime.UtcNow,
                modified_by = Constants.USER_ADMIN,
                slug = Constants.MEDIA_NATURE_2.Slug
            },
            new {
                category_id = Constants.CATEGORY_TRAVEL.Id,
                media_id = Constants.MEDIA_TRAVEL_1.Id,
                is_teaser = true,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN,
                modified = DateTime.UtcNow,
                modified_by = Constants.USER_ADMIN,
                slug = Constants.MEDIA_TRAVEL_1.Slug
            },
            new {
                category_id = Constants.CATEGORY_FOOD.Id,
                media_id = Constants.MEDIA_FOOD_1.Id,
                is_teaser = true,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN,
                modified = DateTime.UtcNow,
                modified_by = Constants.USER_ADMIN,
                slug = Constants.MEDIA_FOOD_1.Slug
            },
            new {
                category_id = Constants.CATEGORY_TRAVEL.Id,
                media_id = Constants.MEDIA_PLACE_MA.Id,
                is_teaser = false,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN,
                modified = DateTime.UtcNow,
                modified_by = Constants.USER_ADMIN,
                slug = Constants.MEDIA_PLACE_MA.Slug
            },
            new {
                category_id = Constants.CATEGORY_TRAVEL.Id,
                media_id = Constants.MEDIA_PLACE_OVERRIDE.Id,
                is_teaser = false,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN,
                modified = DateTime.UtcNow,
                modified_by = Constants.USER_ADMIN,
                slug = Constants.MEDIA_PLACE_OVERRIDE.Slug
            },
            new {
                category_id = Constants.CATEGORY_FOOD.Id,
                media_id = Constants.MEDIA_PLACE_UK.Id,
                is_teaser = false,
                created = DateTime.UtcNow,
                created_by = Constants.USER_ADMIN,
                modified = DateTime.UtcNow,
                modified_by = Constants.USER_ADMIN,
                slug = Constants.MEDIA_PLACE_UK.Slug
            }
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.category_media (category_id, media_id, is_teaser, created, created_by, modified, modified_by, slug)
            VALUES
            (@category_id, @media_id, @is_teaser, @created, @created_by, @modified, @modified_by, @slug);
            """,
            categoryMedia
        );
    }

    async Task PopulateFiles(NpgsqlConnection conn)
    {
        List<DbFile> files = [
            Constants.FILE_NATURE_1,
            Constants.FILE_NATURE_2,
            Constants.FILE_TRAVEL_1,
            Constants.FILE_PLACE_MA,
            Constants.FILE_PLACE_OVERRIDE,
            Constants.FILE_PLACE_UK,
            Constants.FILE_NATURE_1_COVER,
            Constants.FILE_TRAVEL_1_COVER,
            Constants.FILE_PLACE_MA_COVER,
            Constants.FILE_PLACE_OVERRIDE_COVER
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.file (id, media_id, type_id, scale_id, width, height, bytes, path)
            VALUES
            (@id, @mediaId, @typeId, @scaleId, @width, @height, @bytes, @path);
            """,
            files
        );
    }

    async Task PopulatePersonsAndFaces(NpgsqlConnection conn)
    {
        await conn.ExecuteAsync(
            """
            INSERT INTO media.person (id, name, slug, face_count, source_revision, published)
            VALUES (@id, @name, @slug, @faceCount, 1, NOW());
            """,
            new[]
            {
                new
                {
                    id = Constants.PERSON_SHARED,
                    name = "Shared Person",
                    slug = "shared-person",
                    // deliberately wrong: the published count is global, and the
                    // api must compute a per user figure rather than echo this
                    faceCount = 99
                },
                new
                {
                    id = Constants.PERSON_PRIVATE,
                    name = "Private Person",
                    slug = "private-person",
                    faceCount = 99
                },
                new
                {
                    id = Constants.PERSON_TOGGLE,
                    name = "Toggle Person",
                    slug = "toggle-person",
                    faceCount = 99
                }
            }
        );

        await conn.ExecuteAsync(
            """
            UPDATE media.person SET preferred_face_id = @faceId WHERE id = @personId;
            """,
            new { personId = Constants.PERSON_SHARED, faceId = Constants.FACE_SHARED_TRAVEL }
        );

        // johndoe favourites the shared person.  the admin favourites nobody, so
        // the two callers exercise both sides of the flag without either test
        // having to mutate the other's state.
        await conn.ExecuteAsync(
            """
            INSERT INTO media.person_favorite (person_id, created_by, created)
            VALUES (@personId, @userId, NOW());
            """,
            new { personId = Constants.PERSON_SHARED, userId = Constants.USER_JOHNDOE }
        );

        await conn.ExecuteAsync(
            """
            INSERT INTO media.face (
                id, media_id, person_id, box_x, box_y, box_width, box_height,
                detection_score, source_revision, published
            )
            VALUES (
                @id, @mediaId, @personId, 0.1, 0.2, 0.3, 0.4, 0.9, 1, NOW()
            );
            """,
            new[]
            {
                new
                {
                    id = Constants.FACE_SHARED_NATURE,
                    mediaId = Constants.MEDIA_NATURE_1.Id,
                    personId = Constants.PERSON_SHARED
                },
                new
                {
                    id = Constants.FACE_SHARED_TRAVEL,
                    mediaId = Constants.MEDIA_TRAVEL_1.Id,
                    personId = Constants.PERSON_SHARED
                },
                new
                {
                    id = Constants.FACE_PRIVATE_NATURE,
                    mediaId = Constants.MEDIA_NATURE_1.Id,
                    personId = Constants.PERSON_PRIVATE
                },
                // on the travel photo so both the admin and the friend can see
                // this person, and either may favourite them
                new
                {
                    id = Constants.FACE_TOGGLE_TRAVEL,
                    mediaId = Constants.MEDIA_TRAVEL_1.Id,
                    personId = Constants.PERSON_TOGGLE
                }
            }
        );
    }

    async Task PopulateComments(NpgsqlConnection conn)
    {
        List<object> comments = [
            new {
                id = Guid.NewGuid(),
                media_id = Constants.MEDIA_NATURE_1.Id,
                created = DateTime.UtcNow,
                created_by = Constants.USER_JOHNDOE,
                modified = DateTime.UtcNow,
                body = "Great photo!"
            }
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.comment (id, media_id, created, created_by, modified, body)
            VALUES
            (@id, @media_id, @created, @created_by, @modified, @body);
            """,
            comments
        );
    }

    async Task PopulateFavorites(NpgsqlConnection conn)
    {
        List<object> favorites = [
            new {
                media_id = Constants.MEDIA_NATURE_1.Id,
                created_by = Constants.USER_JOHNDOE,
                created = DateTime.UtcNow
            },
            // admin favourites the travel photo, which PERSON_SHARED also appears
            // in, so the person media favourites filter has something to find.
            // deliberately not the nature photo: MediaRepositoryTests.FavoriteMedia
            // toggles admin's favourite on that one, in parallel.
            new {
                media_id = Constants.MEDIA_TRAVEL_1.Id,
                created_by = Constants.USER_ADMIN,
                created = DateTime.UtcNow
            }
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.favorite (media_id, created_by, created)
            VALUES
            (@media_id, @created_by, @created);
            """,
            favorites
        );
    }

    async Task DerivePlaces(NpgsqlConnection conn)
    {
        await conn.ExecuteAsync("SELECT media.assign_all_location_places();");
    }

    async Task PopulateLocations(NpgsqlConnection conn)
    {
        List<object> locations = [
            Constants.LOCATION_MA,
            Constants.LOCATION_NY,
            Constants.LOCATION_UK,
            Constants.LOCATION_UNK
        ];

        await conn.ExecuteAsync(
            """
            INSERT INTO media.location (
                id, latitude, longitude, lookup_date, formatted_address,
                administrative_area_level_1, administrative_area_level_2, administrative_area_level_3,
                country, locality, neighborhood, sub_locality_level_1, sub_locality_level_2,
                postal_code, postal_code_suffix, premise, route, street_number, sub_premise
            )
            VALUES
            (
                @id, @latitude, @longitude, @lookupDate, @formattedAddress,
                @administrativeAreaLevel1, @administrativeAreaLevel2, @administrativeAreaLevel3,
                @country, @locality, @neighborhood, @subLocalityLevel1, @subLocalityLevel2,
                @postalCode, @postalCodeSuffix, @premise, @route, @streetNumber, @subPremise
            );
            """,
            locations
        );
    }

    async Task RefreshMaterializedViews(NpgsqlConnection conn)
    {
        await conn.ExecuteAsync("REFRESH MATERIALIZED VIEW media.category_search;");
        await conn.ExecuteAsync("REFRESH MATERIALIZED VIEW media.category_stats;");
    }
}
