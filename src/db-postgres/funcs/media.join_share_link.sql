-- lets whoever is signed in with _external_id keep access to the category a view only link
-- shows, making them a user if they are not one yet.
--
-- they get the category shared with them by themselves, just as media.set_category_person does
-- it, and nothing else: no group, and no role.  so it lasts after the link is turned off, and a
-- photo restricted to some groups stays hidden from them.
--
-- somebody who sees the category already has nothing to keep, and is not counted as having
-- joined.  one who joined by this link and was removed is refused, or removing them would do
-- nothing until the link is turned off as well.
--
-- it takes the sign-in rather than a user, as they may have none yet, and _new_user_id is the
-- caller's to make, as other ids are.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.join_share_link
(
    _external_id TEXT,
    _token_hash BYTEA,
    _new_user_id UUID
)
RETURNS INTEGER
AS $$
DECLARE
    _link media.share_link%ROWTYPE;
    _member_id UUID;
    _result INTEGER;
BEGIN
    -- held, so that turning it off either comes first or sees that they joined
    SELECT sl.*
    INTO _link
    FROM media.share_link sl
    WHERE sl.token_hash = _token_hash
    FOR SHARE;

    IF NOT FOUND OR NOT media.get_share_link_can_join(_link.id) THEN
        RAISE NOTICE 'the link is unknown, no longer works, or lets nobody join';
        RETURN 14;
    END IF;

    SELECT l.user_id, l.result
    INTO _member_id, _result
    FROM media.let_in(_external_id, _new_user_id, 'user.join_link', JSONB_BUILD_OBJECT('linkId', _link.id, 'label', _link.label)) l;

    IF _result <> 0 THEN
        RETURN _result;
    END IF;

    IF EXISTS (SELECT 1 FROM media.user_category uc WHERE uc.user_id = _member_id AND uc.category_id = _link.category_id) THEN
        RETURN 0;
    END IF;

    INSERT INTO media.share_link_join (link_id, user_id, created)
    VALUES (_link.id, _member_id, NOW())
    ON CONFLICT (link_id, user_id) DO NOTHING;

    IF NOT FOUND THEN
        RAISE NOTICE 'user % joined by link % before, and was removed', _member_id, _link.id;
        RETURN 23;
    END IF;

    INSERT INTO media.category_group (category_id, group_id, created, created_by)
    VALUES (_link.category_id, media.ensure_personal_group(_member_id), NOW(), _link.created_by)
    ON CONFLICT (category_id, group_id) DO NOTHING;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    SELECT
        _member_id,
        'category.join_link',
        'category',
        _link.category_id,
        JSONB_BUILD_OBJECT('userId', u.id, 'name', u.name, 'linkId', _link.id, 'label', _link.label)
    FROM media.user u
    WHERE u.id = _member_id;

    PERFORM media.mark_access_changed(ARRAY[_member_id]);

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.join_share_link
    TO maw_media;
