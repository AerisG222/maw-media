-- a landmark's wikipedia title, if the caller may open its summary: only when
-- it is listed on some media they can see the location of (media.media_landmark).  null
-- otherwise, for a landmark that does not exist and one they may not see alike.
--
-- the api fetches the summary with this title, never one from the request, so
-- the summary route can only ever reach articles the worker found - it is not a
-- way to make the api fetch arbitrary pages.
CREATE OR REPLACE FUNCTION media.get_landmark_title
(
    _user_id UUID,
    _landmark_id TEXT
)
RETURNS TEXT
AS $$
    SELECT ml.title
    FROM media.media_landmark ml
    WHERE ml.landmark_id = _landmark_id
        AND EXISTS (
            SELECT 1
            FROM media.user_located_media um
            WHERE um.media_id = ml.media_id
                AND um.user_id = _user_id
        )
    LIMIT 1;
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_landmark_title
    TO maw_media;
