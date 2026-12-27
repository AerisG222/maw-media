-- 2026-12-27 - not by place, where a category hides locations from the caller
-- 2026-11-12 - match partial words, through media.build_search_query
-- 2026-11-01 - break rank ties in the final order, so the row a page drops is the extra one
-- 2026-10-31 - add _favorites_only and _media_type
-- 2025-11-04 - add slug to return
DROP FUNCTION IF EXISTS media.search_categories;

-- we (plan to) only return 24 results from the api at a time - so if we do return a 25th result, then we know more are available
CREATE OR REPLACE FUNCTION media.search_categories
(
    _user_id UUID,
    _search_term TEXT,
    _offset INTEGER = 0,
    _limit INTEGER = 25,
    _exclude_src_files BOOLEAN = False,
    _favorites_only BOOLEAN = False,
    _media_type TEXT = NULL
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    year SMALLINT,
    slug TEXT,
    effective_date DATE,
    modified TIMESTAMPTZ,
    is_favorite BOOLEAN,
    media_id UUID,
    media_type TEXT,
    media_is_favorite BOOLEAN,
    file_id UUID,
    file_path TEXT,
    file_type TEXT,
    file_scale TEXT,
    media_types TEXT[]
)
AS $$
DECLARE
    _query TSQUERY := media.build_search_query(_search_term);
    _is_admin BOOLEAN := media.get_is_admin(_user_id);
BEGIN
    -- nothing searchable was typed
    IF _query IS NULL THEN
        RETURN;
    END IF;

    RETURN QUERY
    WITH search_results AS
    (
        SELECT DISTINCT
            uc.category_id,
            r.search_rank
        FROM media.user_category uc
        INNER JOIN media.category_search cs
            ON uc.category_id = cs.category_id
            AND cs.search_vector @@ _query
        INNER JOIN media.category xc
            ON xc.id = uc.category_id
        CROSS JOIN LATERAL
        (
            -- the rule is media.user_located_media's
            SELECT xc.hide_locations AND NOT _is_admin AND xc.owner_id IS DISTINCT FROM _user_id AS is_hidden
        ) h
        CROSS JOIN LATERAL
        (
            -- by the same vector it was found with, or the order would tell
            SELECT TS_RANK
            (
                CASE WHEN h.is_hidden THEN cs.search_vector_without_places ELSE cs.search_vector END,
                _query
            ) AS search_rank
        ) r
        WHERE
            uc.user_id = _user_id
            -- as well as the first, which is the one with an index and matches whatever
            -- this does: a search only ever asks for words, never for their absence
            AND (NOT h.is_hidden OR cs.search_vector_without_places @@ _query)
            -- here rather than on the rows that come back, so a page of 25 is still
            -- 25 of what was asked for.
            --
            -- favourites means the category's own flag, unlike the person and place
            -- listings, which also count one holding a favourite photo: search shows
            -- the same tile as the categories page, where the flag is what favourite
            -- means.
            AND (
                _favorites_only = FALSE
                OR EXISTS (
                    SELECT 1
                    FROM media.category_favorite xcf
                    WHERE xcf.category_id = uc.category_id
                        AND xcf.created_by = _user_id
                )
            )
            -- over the caller's media rather than the category's, for the reason the
            -- types CTE below gives: a video restricted away from them should not
            -- make the category answer to "videos".
            AND (
                _media_type IS NULL
                OR EXISTS (
                    SELECT 1
                    FROM media.user_media xfum
                    INNER JOIN media.media xfm
                        ON xfm.id = xfum.media_id
                    INNER JOIN media.type xft
                        ON xft.id = xfm.type_id
                    WHERE xfum.category_id = uc.category_id
                        AND xfum.user_id = _user_id
                        AND xft.code = _media_type
                )
            )
        ORDER BY
            r.search_rank DESC,
            uc.category_id
        LIMIT _limit
        OFFSET _offset
    ),
    types AS
    (
        -- 2026-10-06 - the kinds of media on each category of this page, once.
        --
        -- computed over the caller's media rather than the category's, so a media
        -- restricted away from them cannot surface as a type: "video" on a tile
        -- whose only video is hidden says the hidden one exists.  and computed
        -- here, grouped over the page, rather than as a subquery per output row -
        -- that ran once per teaser file, ~10 per category, and each run rebuilt
        -- the caller's access from scratch.
        SELECT
            xum.category_id,
            ARRAY_AGG(DISTINCT xt.code ORDER BY xt.code) AS media_types
        FROM search_results tsr
        INNER JOIN media.user_media xum
            ON xum.category_id = tsr.category_id
            AND xum.user_id = _user_id
        INNER JOIN media.media xm
            ON xm.id = xum.media_id
        INNER JOIN media.type xt
            ON xt.id = xm.type_id
        GROUP BY xum.category_id
    )
    SELECT
        c.id,
        c.name,
        c.year,
        c.slug,
        c.effective_date,
        c.modified,
        CASE WHEN cf.category_id
            IS NOT NULL THEN true
            ELSE false
            END AS is_favorite,
        cm.media_id,
        md.media_type,
        CASE WHEN f.media_id
            IS NOT NULL THEN true
            ELSE false
            END AS media_is_favorite,
        md.file_id,
        md.file_path,
        md.file_type,
        md.file_scale,
        t.media_types
    FROM media.category c
    INNER JOIN search_results sr
        ON c.id = sr.category_id
    INNER JOIN media.category_media cm
        ON c.id = cm.category_id
        AND cm.is_teaser = true
    INNER JOIN media.media_detail md
        ON cm.media_id = md.media_id
        AND (
            _exclude_src_files = FALSE
            OR
            md.file_scale <> 'src'
        )
    LEFT OUTER JOIN media.favorite f
        ON cm.media_id = f.media_id
        AND f.created_by = _user_id
    LEFT OUTER JOIN media.category_favorite cf
        ON c.id = cf.category_id
        AND cf.created_by = _user_id
    -- LEFT, as the subquery it replaces returned null rather than dropping the
    -- row - though every category here holds at least the media that put it here
    LEFT OUTER JOIN types t
        ON t.category_id = c.id
    -- category id as well as rank, matching the order search_results paged by.  the
    -- caller asks for one more than it keeps and takes the rest from the front, so
    -- with tied ranks in any other order it can keep the extra row and drop a real
    -- one - which the next page then repeats, leaving another category never shown.
    ORDER BY
        sr.search_rank DESC,
        c.id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
ON FUNCTION media.search_categories
TO maw_media;
