-- the groups somebody may choose from, when deciding who may see a category or a
-- restricted media.  media.set_category_groups and media.set_media_groups accept these and
-- no others, by asking this.
--
-- for an admin, every group.  for anybody else with category:share, the site's own: nobody
-- can add to a group somebody else made, as everyone in it would start getting photos its
-- owner did not choose (docs/content-management.md, section 4.4).
--
-- nobody is offered a personal group.  see tables/media.group.sql
--
-- the one place a group's name is looked up: everything else that reads or sets groups
-- uses ids, because two people can each have a "friend".  owner_id tells those apart,
-- and is null for the site's own groups.
--
-- no rows for a caller without category:share.
CREATE OR REPLACE FUNCTION media.get_groups
(
    _user_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    owner_id UUID
)
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'category:share') THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        g.id,
        g.name,
        g.owner_id
    FROM media.group g
    WHERE g.kind = 'normal'
        AND (g.owner_id IS NULL OR media.get_is_admin(_user_id))
    ORDER BY
        g.name,
        g.id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_groups
    TO maw_media;
