-- finds the link a token belongs to, and notes that it was used.
--
-- no rows for one that is off, has ended or never was, without saying which
CREATE OR REPLACE FUNCTION media.open_share_link
(
    _token_hash BYTEA
)
RETURNS TABLE
(
    id UUID,
    expires TIMESTAMPTZ
)
AS $$
BEGIN
    RETURN QUERY
    UPDATE media.share_link sl
    SET last_used = NOW()
    WHERE sl.token_hash = _token_hash
        AND media.get_share_link_state(sl.id) = 'working'
    RETURNING
        sl.id,
        sl.expires;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.open_share_link
    TO maw_media;
