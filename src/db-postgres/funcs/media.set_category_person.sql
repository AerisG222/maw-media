-- shares a category with one person, or stops.  for its owner, with people they know
-- (media.get_people), and for admins.
--
-- a photo in it that is restricted to some groups stays hidden from them: a restriction names
-- groups, and they are not seeing it through one.
--
--   0  done, or it was so already
--   2  no such category, or not the caller's to share; or not somebody they know
--   3  it is the owner, who always sees it
CREATE OR REPLACE FUNCTION media.set_category_person
(
    _user_id UUID,
    _category_id UUID,
    _person_id UUID,
    _shared BOOLEAN
)
RETURNS INTEGER
AS $$
DECLARE
    _owner_id UUID;
BEGIN
    SELECT c.owner_id
    INTO _owner_id
    FROM media.category c
    WHERE c.id = _category_id
        AND (c.owner_id = _user_id OR media.get_is_admin(_user_id))
        AND media.can_change_category(_user_id, _category_id, 'category:share');

    IF NOT FOUND THEN
        RAISE NOTICE 'user % may not share category % with one person', _user_id, _category_id;
        RETURN 2;
    END IF;

    IF _person_id = _owner_id THEN
        RAISE NOTICE 'category % is always shared with its owner', _category_id;
        RETURN 3;
    END IF;

    IF _shared THEN
        IF NOT EXISTS (SELECT 1 FROM media.get_people(_user_id) p WHERE p.id = _person_id) THEN
            RAISE NOTICE 'user % does not know user %', _user_id, _person_id;
            RETURN 2;
        END IF;

        INSERT INTO media.category_group (category_id, group_id, created, created_by)
        VALUES (_category_id, media.ensure_personal_group(_person_id), NOW(), _user_id)
        ON CONFLICT (category_id, group_id) DO NOTHING;
    ELSE
        DELETE FROM media.category_group cg
        USING media.group g
        WHERE g.id = cg.group_id
            AND cg.category_id = _category_id
            AND g.owner_id = _person_id
            AND g.kind = 'personal';
    END IF;

    IF NOT FOUND THEN
        RETURN 0;
    END IF;

    IF NOT _shared THEN
        PERFORM media.mark_access_changed(ARRAY[_person_id]);
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    SELECT
        _user_id,
        CASE WHEN _shared THEN 'category.add_person' ELSE 'category.remove_person' END,
        'category',
        _category_id,
        JSONB_BUILD_OBJECT('userId', u.id, 'name', u.name)
    FROM media.user u
    WHERE u.id = _person_id;

    -- for the reason media.set_category_groups gives
    UPDATE media.category c
    SET modified = NOW(),
        modified_by = _user_id
    WHERE c.id = _category_id;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_category_person
    TO maw_media;
