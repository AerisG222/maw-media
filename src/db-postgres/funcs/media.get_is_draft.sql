-- whether a category is still a draft: shared with nobody but the admins, and with whoever
-- owns it, and shown by no link that works.  not kept anywhere, so sharing it or making a link
-- to it is all it takes to publish it, and undoing that makes it a draft again.
CREATE OR REPLACE FUNCTION media.get_is_draft
(
    _category_id UUID
)
RETURNS BOOLEAN
AS $$
    SELECT NOT EXISTS
    (
        SELECT 1
        FROM media.category_group cg
        INNER JOIN media.category c
            ON c.id = cg.category_id
        INNER JOIN media.group g
            ON g.id = cg.group_id
        WHERE cg.category_id = _category_id
            AND g.id IS DISTINCT FROM media.get_admin_group_id()
            AND NOT (g.kind = 'personal' AND g.owner_id IS NOT DISTINCT FROM c.owner_id)
    )
    AND NOT EXISTS
    (
        SELECT 1
        FROM media.share_link sl
        WHERE sl.category_id = _category_id
            AND media.get_share_link_state(sl.id) = 'working'
    );
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_is_draft
    TO maw_media;
