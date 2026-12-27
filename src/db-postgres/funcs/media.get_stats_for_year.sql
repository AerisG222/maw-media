-- how much there is in each category of a year, of what the caller can see.
--
-- 2026-12-27 - categories the caller cannot see used to be added up as 'Other', with no id.
-- they are left out now, for the reason media.get_stats gives.
CREATE OR REPLACE FUNCTION media.get_stats_for_year
(
    _user_id UUID,
    _year SMALLINT
)
RETURNS TABLE
(
    category_id UUID,
    category_name TEXT,
    media_type TEXT,
    media_count BIGINT,
    file_size NUMERIC(24),
    duration REAL
)
AS $$
BEGIN
    RETURN QUERY
    WITH visible AS MATERIALIZED
    (
        SELECT
            c.id,
            c.name,
            um.media_id
        FROM media.category c
        INNER JOIN media.user_media um
            ON um.category_id = c.id
        WHERE c.year = _year
            AND um.user_id = _user_id
    )
    SELECT
        v.id,
        v.name,
        t.code,
        COUNT(1),
        COALESCE(SUM(s.bytes), 0),
        COALESCE(SUM(m.duration), 0)::REAL
    FROM visible v
    INNER JOIN media.media m
        ON m.id = v.media_id
    INNER JOIN media.type t
        ON t.id = m.type_id
    CROSS JOIN LATERAL
    (
        SELECT SUM(f.bytes) AS bytes
        FROM media.file f
        WHERE f.media_id = v.media_id
    ) s
    GROUP BY
        v.id,
        v.name,
        t.code
    ORDER BY
        v.name,
        v.id,
        t.code;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_stats_for_year
    TO maw_media;
