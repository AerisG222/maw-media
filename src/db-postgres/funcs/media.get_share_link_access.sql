-- the category a view only link shows, if whoever is signed in with _external_id sees it without
-- the link: so that they can be told so, rather than offered what they have.
--
-- it takes the sign-in rather than a user, as media.join_share_link does.  no rows for anybody
-- who does not see it, nor once the link has stopped working
CREATE OR REPLACE FUNCTION media.get_share_link_access
(
    _external_id TEXT,
    _token_hash BYTEA
)
RETURNS TABLE
(
    year SMALLINT,
    slug TEXT
)
AS $$
BEGIN
    RETURN QUERY
    SELECT
        c.year,
        c.slug
    FROM media.share_link sl
    INNER JOIN media.category c
        ON c.id = sl.category_id
    WHERE sl.token_hash = _token_hash
        AND media.get_share_link_state(sl.id) = 'working'
        AND EXISTS
        (
            SELECT 1
            FROM media.external_identity ei
            INNER JOIN media.user u
                ON u.id = ei.user_id
                AND u.disabled_at IS NULL
            INNER JOIN media.user_category uc
                ON uc.user_id = u.id
            WHERE ei.external_id = _external_id
                AND uc.category_id = sl.category_id
        );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_share_link_access
    TO maw_media;
