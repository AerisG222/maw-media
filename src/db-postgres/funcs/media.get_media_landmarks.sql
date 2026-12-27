-- the landmarks near where one media was taken, nearest first - the where
-- card's "nearby" list.  which landmarks count is media.media_landmark's rule.
--
-- a media the caller cannot see, one with no location, and one whose cell has
-- not been looked up yet all answer no rows: the media route already tells
-- those apart, and an empty list is the honest answer for each.
--
-- bearing_degrees is from the media to the landmark, clockwise from true north,
-- for ranking by the camera's direction where it is recorded (docs/landmarks.md,
-- phase 6).
CREATE OR REPLACE FUNCTION media.get_media_landmarks
(
    _user_id UUID,
    _media_id UUID
)
RETURNS TABLE
(
    landmark_id TEXT,
    title TEXT,
    distance_meters DOUBLE PRECISION,
    bearing_degrees DOUBLE PRECISION
)
AS $$
    SELECT
        ml.landmark_id,
        ml.title,
        ml.distance_meters,
        ml.bearing_degrees
    FROM media.media_landmark ml
    WHERE ml.media_id = _media_id
        -- exists rather than a join: user_located_media has a row per category the media
        -- is in, which would repeat every landmark
        AND EXISTS (
            SELECT 1
            FROM media.user_located_media um
            WHERE um.media_id = _media_id
                AND um.user_id = _user_id
        )
    ORDER BY
        ml.distance_meters,
        ml.title;
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_media_landmarks
    TO maw_media;
