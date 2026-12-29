-- the view only links to the categories somebody may share, whoever made them, the latest
-- first: all of them, or those to one category.
--
-- by the category and not by who made the link, so that whoever a category is given to sees, and
-- can turn off, what the last owner sent.  an admin has everybody's.
--
-- with the token still encrypted, for the api to give back
CREATE OR REPLACE FUNCTION media.get_share_links
(
    _user_id UUID,
    _category_id UUID = NULL
)
RETURNS TABLE
(
    id UUID,
    category_id UUID,
    category_name TEXT,
    category_year SMALLINT,
    category_slug TEXT,
    label TEXT,
    token_encrypted BYTEA,
    state TEXT,
    created TIMESTAMPTZ,
    created_by UUID,
    created_by_name TEXT,
    expires TIMESTAMPTZ,
    last_used TIMESTAMPTZ
)
AS $$
BEGIN
    RETURN QUERY
    WITH linked AS MATERIALIZED
    (
        -- each category asked about once, however many links it has
        SELECT
            c.id,
            c.name,
            c.year,
            c.slug
        FROM media.category c
        WHERE (_category_id IS NULL OR c.id = _category_id)
            AND EXISTS (SELECT 1 FROM media.share_link x WHERE x.category_id = c.id)
            AND media.can_change_category(_user_id, c.id, 'category:share')
    )
    SELECT
        sl.id,
        l.id,
        l.name,
        l.year,
        l.slug,
        sl.label,
        sl.token_encrypted,
        media.get_share_link_state(sl.id),
        sl.created,
        sl.created_by,
        u.name,
        sl.expires,
        sl.last_used
    FROM linked l
    INNER JOIN media.share_link sl
        ON sl.category_id = l.id
    INNER JOIN media.user u
        ON u.id = sl.created_by
    ORDER BY
        sl.created DESC,
        sl.id DESC;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_share_links
    TO maw_media;
