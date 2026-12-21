-- whether a landmark stood on a given day, as far as wikidata can say.
--
-- only ever answers false when it is sure: the *earliest* the landmark could
-- have begun is after the day, or the *latest* it could have ended is before it.
-- a date known to the year counts the whole year, to the month the whole month.
-- anything coarser than a year (a decade, a century) is treated as unknown -
-- photographs here start in 1977, and nothing dated that loosely is new enough
-- to matter.  no date at all is the common case, and means true.
--
-- _at is a date, not an instant: media.created is the capture time, and the day
-- it falls on in utc is near enough for dates that are mostly years.
CREATE OR REPLACE FUNCTION media.landmark_existed
(
    _began DATE,
    _began_precision SMALLINT,
    _ended DATE,
    _ended_precision SMALLINT,
    _at DATE
)
RETURNS BOOLEAN
AS $$
    SELECT NOT COALESCE(
        CASE
            WHEN _began_precision >= 11 THEN _began
            WHEN _began_precision = 10 THEN DATE_TRUNC('month', _began)::DATE
            WHEN _began_precision = 9 THEN DATE_TRUNC('year', _began)::DATE
        END > _at,
        FALSE
    )
    AND NOT COALESCE(
        CASE
            WHEN _ended_precision >= 11 THEN _ended
            WHEN _ended_precision = 10 THEN (DATE_TRUNC('month', _ended) + INTERVAL '1 month - 1 day')::DATE
            WHEN _ended_precision = 9 THEN (DATE_TRUNC('year', _ended) + INTERVAL '1 year - 1 day')::DATE
        END < _at,
        FALSE
    );
$$ LANGUAGE sql IMMUTABLE PARALLEL SAFE;

GRANT EXECUTE
    ON FUNCTION media.landmark_existed
    TO maw_media;
