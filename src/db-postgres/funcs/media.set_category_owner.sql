-- gives a category to somebody else, or with no _owner_id to the library.  for admins: an owner
-- cannot hand somebody what they did not ask for, nor add to the library.
--
--   0  done, or it was so already
--   1  the caller is not an admin
--   2  no such category, or no such user
--  10  one of the photos that would go with it is the cover of a place.  only the library's may
--      be one - see media.get_is_private
--  12  the user is disabled
--
-- its photos go with it, or the new owner could not correct them: those that had the same owner
-- as the category, and are only here.  one that is in another category as well stays whose it
-- was, as does what somebody else added, which was never the owner's to give.
--
-- who it is shared with stays as it was, but for whoever had it: they saw it as its owner, and
-- now only do through a group it is shared with.  an admin can share it with them again.
--
-- a restricted photo stays restricted.  a personal group in a restriction is its owner's, so it
-- is swapped for the new one's; see media.publish_media, which adds it in the first place.
--
-- the numbers are among those in media.can_manage_user.
CREATE OR REPLACE FUNCTION media.set_category_owner
(
    _user_id UUID,
    _category_id UUID,
    _owner_id UUID
)
RETURNS INTEGER
AS $$
DECLARE
    _old_owner_id UUID;
    _old_personal UUID;
    _disabled_at TIMESTAMPTZ;
    _admin_group_id UUID = media.get_admin_group_id();
    _viewers UUID[];
    _moving UUID[];
BEGIN
    IF NOT media.get_is_admin(_user_id) THEN
        RAISE NOTICE 'user % is not an admin', _user_id;
        RETURN 1;
    END IF;

    SELECT c.owner_id
    INTO _old_owner_id
    FROM media.category c
    WHERE c.id = _category_id
    FOR NO KEY UPDATE;

    IF NOT FOUND THEN
        RAISE NOTICE 'there is no category %', _category_id;
        RETURN 2;
    END IF;

    IF _old_owner_id IS NOT DISTINCT FROM _owner_id THEN
        RETURN 0;
    END IF;

    IF _owner_id IS NOT NULL THEN
        SELECT u.disabled_at
        INTO _disabled_at
        FROM media.user u
        WHERE u.id = _owner_id;

        IF NOT FOUND THEN
            RAISE NOTICE 'there is no user %', _owner_id;
            RETURN 2;
        END IF;

        IF _disabled_at IS NOT NULL THEN
            RAISE NOTICE 'user % is disabled', _owner_id;
            RETURN 12;
        END IF;
    ELSIF _admin_group_id IS NULL THEN
        -- as in media.create_category
        RAISE EXCEPTION 'there is no admin group to share category % with', _category_id;
    END IF;

    -- one waiting for another category was offered to it by whoever has it now, so it stays theirs
    _moving := ARRAY
    (
        SELECT m.id
        FROM media.category_media cm
        INNER JOIN media.media m
            ON m.id = cm.media_id
        WHERE cm.category_id = _category_id
            AND m.owner_id IS NOT DISTINCT FROM _old_owner_id
            AND NOT EXISTS
            (
                SELECT 1
                FROM media.category_media other
                WHERE other.media_id = m.id
                    AND other.category_id <> _category_id
            )
            AND NOT EXISTS
            (
                SELECT 1
                FROM media.category_submission s
                WHERE s.media_id = m.id
                    AND s.category_id <> _category_id
            )
        ORDER BY m.id
    );

    IF _owner_id IS NOT NULL
        AND EXISTS (SELECT 1 FROM media.place p WHERE p.cover_media_id = ANY(_moving))
    THEN
        RAISE NOTICE 'a photo in category % is the cover of a place', _category_id;
        RETURN 10;
    END IF;

    _viewers := ARRAY(SELECT uc.user_id FROM media.user_category uc WHERE uc.category_id = _category_id);

    UPDATE media.category c
    SET owner_id = _owner_id,
        modified = NOW(),
        modified_by = _user_id
    WHERE c.id = _category_id;

    UPDATE media.media m
    SET owner_id = _owner_id
    WHERE m.id = ANY(_moving);

    -- the admins always see it, and so does whoever owns it
    INSERT INTO media.category_group (category_id, group_id, created, created_by)
    SELECT _category_id, g.id, NOW(), _user_id
    FROM UNNEST
    (
        ARRAY
        [
            _admin_group_id,
            CASE WHEN _owner_id IS NOT NULL THEN media.ensure_personal_group(_owner_id) END
        ]
    ) AS g(id)
    WHERE g.id IS NOT NULL
    ON CONFLICT (category_id, group_id) DO NOTHING;

    -- null when the library had it
    SELECT g.id
    INTO _old_personal
    FROM media.group g
    WHERE g.owner_id = _old_owner_id
        AND g.kind = 'personal';

    -- first the new, so that no photo is without a restriction it had.  one that only its owner
    -- could see is left to the admins when it goes to the library
    INSERT INTO media.media_group (media_id, group_id, created, created_by)
    SELECT DISTINCT cm.media_id, g.id, NOW(), _user_id
    FROM media.category_media cm
    INNER JOIN media.media_group mg
        ON mg.media_id = cm.media_id
    INNER JOIN media.group g
        ON (g.owner_id = _owner_id AND g.kind = 'personal')
        OR
        (
            _owner_id IS NULL
            AND g.id = _admin_group_id
            AND NOT EXISTS
            (
                SELECT 1
                FROM media.media_group rest
                WHERE rest.media_id = cm.media_id
                    AND rest.group_id <> _old_personal
            )
        )
    WHERE cm.category_id = _category_id
    ON CONFLICT (media_id, group_id) DO NOTHING;

    DELETE FROM media.category_group cg
    WHERE cg.category_id = _category_id
        AND cg.group_id = _old_personal;

    -- unless it still says something: it is theirs, or in another category they see themselves
    DELETE FROM media.media_group mg
    USING media.category_media cm, media.media m
    WHERE cm.category_id = _category_id
        AND mg.media_id = cm.media_id
        AND m.id = cm.media_id
        AND mg.group_id = _old_personal
        AND m.owner_id IS DISTINCT FROM _old_owner_id
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.category_media other
            INNER JOIN media.category_group cg
                ON cg.category_id = other.category_id
            WHERE other.media_id = mg.media_id
                AND cg.group_id = _old_personal
        );

    -- what the owner before asked for, and was told, is not the new one's
    DELETE FROM media.share_request sr
    WHERE sr.category_id = _category_id;

    -- category:contribute decides for the library - see media.set_category_contribute
    IF _owner_id IS NULL THEN
        UPDATE media.category_group cg
        SET can_contribute = FALSE
        WHERE cg.category_id = _category_id
            AND cg.can_contribute;
    END IF;

    PERFORM media.mark_access_changed
    (
        ARRAY
        (
            SELECT v.id
            FROM UNNEST(_viewers) AS v(id)

            EXCEPT

            SELECT uc.user_id
            FROM media.user_category uc
            WHERE uc.category_id = _category_id
        )
    );

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'category.set_owner',
        'category',
        _category_id,
        JSONB_BUILD_OBJECT
        (
            'from', (SELECT JSONB_BUILD_OBJECT('userId', u.id, 'name', u.name) FROM media.user u WHERE u.id = _old_owner_id),
            'to', (SELECT JSONB_BUILD_OBJECT('userId', u.id, 'name', u.name) FROM media.user u WHERE u.id = _owner_id),
            'media', _moving
        )
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_category_owner
    TO maw_media;
