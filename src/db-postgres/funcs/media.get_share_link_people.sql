-- who joined by a view only link and still has access by themselves, for whoever may share its
-- category.  not somebody since removed, nor one who now sees it through a group instead, or
-- has since been given the category.
--
-- the address is there for the reason media.get_group_members gives.
CREATE OR REPLACE FUNCTION media.get_share_link_people
(
    _user_id UUID,
    _link_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    email TEXT,
    email_verified BOOLEAN,
    added TIMESTAMPTZ
)
AS $$
BEGIN
    RETURN QUERY
    SELECT
        u.id,
        u.name,
        u.email,
        COALESCE(u.email_verified, FALSE),
        j.created
    FROM media.share_link sl
    INNER JOIN media.category c
        ON c.id = sl.category_id
    INNER JOIN media.share_link_join j
        ON j.link_id = sl.id
    INNER JOIN media.group g
        ON g.owner_id = j.user_id
        AND g.kind = 'personal'
        AND g.owner_id IS DISTINCT FROM c.owner_id
    INNER JOIN media.category_group cg
        ON cg.group_id = g.id
        AND cg.category_id = sl.category_id
    INNER JOIN media.user u
        ON u.id = j.user_id
    WHERE sl.id = _link_id
        AND media.can_change_category(_user_id, sl.category_id, 'category:share')
    ORDER BY
        LOWER(u.name),
        u.id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_share_link_people
    TO maw_media;
