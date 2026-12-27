-- 2026-12-27 - add search_vector_without_places
-- 2026-11-12 - add the category year
-- 2026-08-22 - add person names
--
-- dropped rather than left to CREATE ... IF NOT EXISTS, which would silently
-- skip an existing view and leave the new column out of the vector.  the CREATE
-- populates as it goes, so the view is queryable again by the time the deploy
-- finishes rather than empty until the nightly refresh.
DROP MATERIALIZED VIEW IF EXISTS media.category_search;

CREATE MATERIALIZED VIEW IF NOT EXISTS media.category_search
AS
WITH category_person_data AS
(
    -- computed apart from the main aggregate rather than joined into it.  that
    -- query already fans out comments x locations x points of interest per
    -- media; multiplying by faces as well would turn a category of 500 photos
    -- into thousands of extra rows to aggregate, for a value that does not
    -- depend on any of them.
    --
    -- DISTINCT because a person in 200 photos of one category should not
    -- out-rank a category that merely names them - term frequency would
    -- otherwise make membership count as relevance.
    SELECT
        cm.category_id,
        STRING_AGG(DISTINCT p.name, ' ') AS person_names
    FROM media.category_media cm
    INNER JOIN media.face f
        ON f.media_id = cm.media_id
    INNER JOIN media.person p
        ON p.id = f.person_id
        -- unnamed and triaged clusters are not people to search for, matching
        -- media.get_persons
        AND p.name IS NOT NULL
        AND p.status_code IS NULL
    GROUP BY
        cm.category_id
),
category_search_data AS
(
    SELECT
        c.id AS category_id,
        c.name AS category_name,
        c.year AS category_year,
        COALESCE(STRING_AGG (comm.body, ' '), '') AS comment_text,
        COALESCE(STRING_AGG(l.administrative_area_level_1, ' '), '') AS location_administrative_area_level_1,
        COALESCE(STRING_AGG(l.administrative_area_level_2, ' '), '') AS location_administrative_area_level_2,
        COALESCE(STRING_AGG(l.administrative_area_level_3, ' '), '') AS location_administrative_area_level_3,
        COALESCE(STRING_AGG(l.country, ' '), '') AS location_country,
        COALESCE(STRING_AGG(l.formatted_address, ' '), '') AS location_formatted_address,
        COALESCE(STRING_AGG(l.locality, ' '), '') AS location_locality,
        COALESCE(STRING_AGG(l.neighborhood, ' '), '') AS location_neighborhood,
        COALESCE(STRING_AGG(l.postal_code, ' '), '') AS location_postal_code,
        COALESCE(STRING_AGG(l.postal_code_suffix, ' '), '') AS location_postal_suffix,
        COALESCE(STRING_AGG(l.premise, ' '), '') AS location_premise,
        COALESCE(STRING_AGG(l.route, ' '), '') AS location_route,
        COALESCE(STRING_AGG(l.sub_locality_level_1, ' '), '') AS location_sub_locality_level_1,
        COALESCE(STRING_AGG(l.sub_locality_level_2, ' '), '') AS location_sub_locality_level_2,
        COALESCE(STRING_AGG(l.sub_premise, ' '), '') AS location_sub_premise,
        COALESCE(STRING_AGG(poi.type, ' '), '') AS poi_type,
        COALESCE(STRING_AGG(poi.name, ' '), '') AS poi_name,
        COALESCE(MAX(cpd.person_names), '') AS person_names
    FROM media.category c
    INNER JOIN media.category_media cm
        ON cm.category_id = c.id
    INNER JOIN media.media m
        ON cm.media_id = m.id
    LEFT OUTER JOIN media.comment comm
        ON comm.media_id = m.id
    LEFT OUTER JOIN media.location l
        ON l.id = COALESCE(m.location_override_id, m.location_id)
    LEFT OUTER JOIN media.point_of_interest poi
        ON poi.location_id = l.id
    -- one row per category, so MAX above is just "take the single value" rather
    -- than an aggregate with anything to choose between
    LEFT OUTER JOIN category_person_data cpd
        ON cpd.category_id = c.id
    GROUP BY
        c.id,
        c.name,
        c.year
)
SELECT
    category_id,
    SETWEIGHT(TO_TSVECTOR('english', category_name), 'A')
        -- B, the tier directly below the category name: a category *named* for
        -- someone should still beat one that merely contains them.  this shares
        -- the tier with comments and point of interest names, since postgres
        -- offers four weights and A is spoken for.
        || SETWEIGHT(TO_TSVECTOR('english', person_names), 'B')
        || SETWEIGHT(TO_TSVECTOR('english', comment_text), 'B')
        || SETWEIGHT(TO_TSVECTOR('english', poi_type), 'B')
        || SETWEIGHT(TO_TSVECTOR('english', poi_name), 'B')
        || SETWEIGHT(TO_TSVECTOR('english', location_administrative_area_level_1), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_administrative_area_level_2), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_administrative_area_level_3), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_country), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_formatted_address), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_locality), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_neighborhood), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_postal_code), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_postal_suffix), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_premise), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_route), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_sub_locality_level_1), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_sub_locality_level_2), 'C')
        || SETWEIGHT(TO_TSVECTOR('english', location_sub_premise), 'C')
        -- D, the lowest: a year narrows a search ('christmas 2019') far more
        -- often than it is the thing searched for, and a category that only
        -- mentions 2019 somewhere should not be outranked by every category from
        -- that year.  simple rather than english, as a year has nothing to stem.
        || SETWEIGHT(TO_TSVECTOR('simple', COALESCE(category_year::TEXT, '')), 'D')
        AS search_vector,
    -- the same, less what says where: for whoever a category hides that from
    -- (media.user_located_media), who could otherwise find it by searching for a town.  a
    -- second vector rather than leaving it out of the first, so that hiding takes effect at
    -- once and not when this is next refreshed, and its owner can still search by place.
    SETWEIGHT(TO_TSVECTOR('english', category_name), 'A')
        || SETWEIGHT(TO_TSVECTOR('english', person_names), 'B')
        || SETWEIGHT(TO_TSVECTOR('english', comment_text), 'B')
        || SETWEIGHT(TO_TSVECTOR('simple', COALESCE(category_year::TEXT, '')), 'D')
        AS search_vector_without_places
FROM category_search_data
ORDER BY category_id;

CREATE INDEX IF NOT EXISTS idx_media_category_search$search_vector
ON media.category_search
USING GIN (search_vector);

-- what refreshing it without making searches wait needs
CREATE UNIQUE INDEX IF NOT EXISTS uq_media_category_search$category_id
ON media.category_search (category_id);

-- MAINTAIN is what lets the api refresh it, which otherwise only its owner may
GRANT SELECT, MAINTAIN
ON media.category_search
TO maw_media;
