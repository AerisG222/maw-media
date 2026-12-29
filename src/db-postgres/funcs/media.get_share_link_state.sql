-- whether a view only link works: the one place this is decided.
--
--   working
--   off       turned off, for good
--   ended     its end date has passed, though that can still be moved
--
-- null for a link that does not exist
CREATE OR REPLACE FUNCTION media.get_share_link_state
(
    _id UUID
)
RETURNS TEXT
AS $$
BEGIN
    RETURN
    (
        SELECT
            CASE
                WHEN sl.revoked_at IS NOT NULL THEN 'off'
                WHEN sl.expires <= NOW() THEN 'ended'
                ELSE 'working'
            END
        FROM media.share_link sl
        WHERE sl.id = _id
    );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_share_link_state
    TO maw_media;
