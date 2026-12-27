-- the groups one category is shared with, and those the caller could share it with.  the one
-- place that says who may share with whom: media.set_category_groups accepts what this has
-- (docs/content-management.md, section 4.4).
--
--   an admin                      any group
--   whoever owns the category     their own groups, and the site groups they are in
--   category:share, the library   the site's groups
--
-- one it is shared with already is there whoever put it there, and may stay.  never a personal
-- group - those are media.get_category_people.
--
-- needs_review: an admin has to agree first, so it has to be asked for with
-- media.request_category_share.  only for an owner without category:publish, and a site group.
-- request is 'waiting' or 'declined' if they have asked.
--
-- no rows for a caller who may not change who sees it.
CREATE OR REPLACE FUNCTION media.get_category_sharing
(
    _user_id UUID,
    _category_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT,
    owner_id UUID,
    owner_name TEXT,
    is_admin BOOLEAN,
    is_shared BOOLEAN,
    needs_review BOOLEAN,
    request TEXT
)
AS $$
DECLARE
    _is_admin BOOLEAN = media.get_is_admin(_user_id);
    _needs_review BOOLEAN;
    _owner_id UUID;
BEGIN
    IF NOT media.can_change_category(_user_id, _category_id, 'category:share') THEN
        RETURN;
    END IF;

    SELECT c.owner_id
    INTO _owner_id
    FROM media.category c
    WHERE c.id = _category_id;

    -- anybody who is not an admin and gets this far with a category that has an owner is them
    _needs_review := NOT _is_admin
        AND _owner_id IS NOT NULL
        AND NOT media.has_permission(_user_id, 'category:publish');

    RETURN QUERY
    SELECT
        g.id,
        g.name,
        g.owner_id,
        o.name,
        g.id IS NOT DISTINCT FROM media.get_admin_group_id(),
        cg.group_id IS NOT NULL,
        _needs_review AND cg.group_id IS NULL AND g.owner_id IS NULL,
        CASE
            WHEN cg.group_id IS NOT NULL OR sr.group_id IS NULL OR sr.approved THEN NULL
            WHEN sr.decided_at IS NULL THEN 'waiting'
            ELSE 'declined'
        END
    FROM media.group g
    LEFT OUTER JOIN media.user o
        ON o.id = g.owner_id
    LEFT OUTER JOIN media.category_group cg
        ON cg.group_id = g.id
        AND cg.category_id = _category_id
    LEFT OUTER JOIN media.share_request sr
        ON sr.group_id = g.id
        AND sr.category_id = _category_id
    WHERE g.kind = 'normal'
        AND
        (
            cg.group_id IS NOT NULL
            OR _is_admin
            OR (_owner_id IS NULL AND g.owner_id IS NULL)
            OR g.owner_id = _owner_id
            OR
            (
                g.owner_id IS NULL
                AND EXISTS
                (
                    SELECT 1
                    FROM media.user_group ug
                    WHERE ug.group_id = g.id
                        AND ug.user_id = _user_id
                )
            )
        )
    ORDER BY
        LOWER(g.name),
        g.id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_category_sharing
    TO maw_media;
