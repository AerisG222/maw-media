-- how much there is that the caller can see, by year and type.
--
-- 2026-12-27 - what the caller can see, counted when asked.
--
-- it used to be the whole library for everybody, from a materialized view.  that was fine
-- while everybody was family, and stops being so once people are invited to see one thing:
-- the size of the rest is not theirs to know (docs/content-management.md, section 4.6).
-- a total per category would have been enough for that, but not for photos restricted to
-- some of the groups that see a category, so this counts media rather than adding up
-- categories.
--
-- the view was refreshed once a night, so this is also no longer up to a day behind.  it costs
-- 0.7s on the dev restore, against 2ms, nearly all of it adding up the sizes of 1.9 million
-- files.
DROP MATERIALIZED VIEW IF EXISTS media.category_stats;

CREATE OR REPLACE FUNCTION media.get_stats
(
    _user_id UUID
)
RETURNS TABLE
(
    year SMALLINT,
    category_count BIGINT,
    media_type TEXT,
    media_count BIGINT,
    file_size NUMERIC(24),
    duration REAL

)
AS $$
BEGIN
    RETURN QUERY
    WITH counted AS
    (
        SELECT
            c.year,
            um.category_id,
            m.type_id,
            COUNT(1) AS media_count,
            SUM(s.bytes) AS bytes,
            SUM(m.duration) AS duration
        FROM media.user_media um
        INNER JOIN media.category c
            ON c.id = um.category_id
        INNER JOIN media.media m
            ON m.id = um.media_id
        LEFT OUTER JOIN
        (
            SELECT
                f.media_id,
                SUM(f.bytes) AS bytes
            FROM media.file f
            GROUP BY f.media_id
        ) s
            ON s.media_id = um.media_id
        WHERE um.user_id = _user_id
        GROUP BY
            c.year,
            um.category_id,
            m.type_id
    ),
    categories AS
    (
        SELECT
            ct.year,
            COUNT(DISTINCT ct.category_id) AS category_count
        FROM counted ct
        GROUP BY ct.year
    )
    SELECT
        ct.year,
        cs.category_count,
        t.code,
        SUM(ct.media_count)::BIGINT,
        COALESCE(SUM(ct.bytes), 0),
        COALESCE(SUM(ct.duration), 0)::REAL
    FROM counted ct
    INNER JOIN categories cs
        ON cs.year = ct.year
    INNER JOIN media.type t
        ON t.id = ct.type_id
    GROUP BY
        ct.year,
        cs.category_count,
        t.code
    ORDER BY
        ct.year DESC,
        t.code;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_stats
    TO maw_media;
