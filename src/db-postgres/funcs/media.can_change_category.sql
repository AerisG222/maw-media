-- whether a user may change one category, given the permission that kind of change needs.
--
-- the one place this is decided, for a category as media.get_changeable_media does for its
-- photos.  docs/content-management.md, section 3.1:
--
--   an admin                 any category, including one hidden from them
--   whoever owns it          theirs, while they can see it
--   whoever has _permission  those in the library that they can see
--
-- false for a category that does not exist, and for anybody disabled.
--
-- a permission never reaches what somebody else owns, however it is shared: it comes from an
-- admin, and what Anna has is not an admin's to hand out.
--
-- before 2026-12-27 whoever had created a category could change it.  that is history now, and
-- owner_id decides: media.category.
CREATE OR REPLACE FUNCTION media.can_change_category
(
    _user_id UUID,
    _category_id UUID,
    _permission TEXT
)
RETURNS BOOLEAN
AS $$
BEGIN
    IF media.get_is_admin(_user_id) THEN
        RETURN EXISTS (SELECT 1 FROM media.category c WHERE c.id = _category_id);
    END IF;

    RETURN EXISTS
    (
        SELECT 1
        FROM media.category c
        INNER JOIN media.user_category uc
            ON uc.category_id = c.id
        INNER JOIN media.user u
            ON u.id = uc.user_id
        WHERE c.id = _category_id
            AND uc.user_id = _user_id
            AND u.disabled_at IS NULL
            AND
            (
                c.owner_id = _user_id
                OR (c.owner_id IS NULL AND media.has_permission(_user_id, _permission))
            )
    );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.can_change_category
    TO maw_media;
