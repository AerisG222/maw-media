-- says whether the people in a group may add photos to a category it is shared with, for whoever
-- owns the category to approve: media.get_add_media_mode.
--
--   0  done
--   2  the caller may not change who sees this category, or it is the library's, where
--      category:contribute decides
--   5  the category is not shared with this group, or it is the admins', who can already
--
-- taking it away leaves what is waiting.  no longer sharing with the group takes it away too.
CREATE OR REPLACE FUNCTION media.set_category_contribute
(
    _user_id UUID,
    _category_id UUID,
    _group_id UUID,
    _can_contribute BOOLEAN
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.can_change_category(_user_id, _category_id, 'category:share')
        OR EXISTS (SELECT 1 FROM media.category c WHERE c.id = _category_id AND c.owner_id IS NULL)
    THEN
        RAISE NOTICE 'user % may not choose who adds to category %', _user_id, _category_id;
        RETURN 2;
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM media.category_group cg
        INNER JOIN media.group g
            ON g.id = cg.group_id
        WHERE cg.category_id = _category_id
            AND g.id = _group_id
            AND g.kind = 'normal'
            AND g.id IS DISTINCT FROM media.get_admin_group_id()
    )
    THEN
        RAISE NOTICE 'category % is not shared with group %', _category_id, _group_id;
        RETURN 5;
    END IF;

    UPDATE media.category_group cg
    SET can_contribute = _can_contribute
    WHERE cg.category_id = _category_id
        AND cg.group_id = _group_id
        AND cg.can_contribute <> _can_contribute;

    IF FOUND THEN
        INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
        VALUES
        (
            _user_id,
            'category.set_contribute',
            'category',
            _category_id,
            JSONB_BUILD_OBJECT('group', media.describe_groups(ARRAY[_group_id])->0, 'canContribute', _can_contribute)
        );
    END IF;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_category_contribute
    TO maw_media;
