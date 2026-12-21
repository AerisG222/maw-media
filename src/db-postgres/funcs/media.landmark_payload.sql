-- the landmarks in a media.set_landmark_cell_result payload, as rows.  one place
-- for the shape, since that function reads it four times.  a landmark repeated
-- within one payload is kept once.
CREATE OR REPLACE FUNCTION media.landmark_payload
(
    _landmarks JSONB
)
RETURNS TABLE
(
    id TEXT,
    title TEXT,
    latitude NUMERIC(8, 6),
    longitude NUMERIC(9, 6),
    began DATE,
    began_precision SMALLINT,
    ended DATE,
    ended_precision SMALLINT,
    classes TEXT[]
)
AS $$
    SELECT DISTINCT ON (p.id)
        p.id,
        p.title,
        p.latitude,
        p.longitude,
        p.began,
        p.began_precision,
        p.ended,
        p.ended_precision,
        COALESCE(p.classes, '{}')
    FROM JSONB_TO_RECORDSET(_landmarks) AS p (
        id TEXT,
        title TEXT,
        latitude NUMERIC(8, 6),
        longitude NUMERIC(9, 6),
        began DATE,
        began_precision SMALLINT,
        ended DATE,
        ended_precision SMALLINT,
        classes TEXT[]
    )
    ORDER BY p.id;
$$ LANGUAGE sql IMMUTABLE;

GRANT EXECUTE
    ON FUNCTION media.landmark_payload
    TO maw_media;
