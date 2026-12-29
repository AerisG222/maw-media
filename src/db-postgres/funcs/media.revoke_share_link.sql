-- turns off a view only link, for good.  by anybody who may share the category, whoever made
-- the link: see media.get_share_links.
--
-- whoever joined by it keeps their access, unless _remove_joined.  that is for the category's
-- owner and admins, as removing one person is.
--
-- returns a status; the meanings are in media.can_manage_user
DROP FUNCTION IF EXISTS media.revoke_share_link(UUID, UUID);

CREATE OR REPLACE FUNCTION media.revoke_share_link
(
    _user_id UUID,
    _id UUID,
    _remove_joined BOOLEAN = FALSE
)
RETURNS INTEGER
AS $$
DECLARE
    _link media.share_link%ROWTYPE;
    _person_id UUID;
    _result INTEGER;
BEGIN
    SELECT sl.*
    INTO _link
    FROM media.share_link sl
    WHERE sl.id = _id
        AND sl.revoked_at IS NULL
    FOR UPDATE;

    IF NOT FOUND OR NOT media.can_change_category(_user_id, _link.category_id, 'category:share') THEN
        RAISE NOTICE 'user % has no link % to turn off', _user_id, _id;
        RETURN 2;
    END IF;

    IF _remove_joined THEN
        FOR _person_id IN SELECT p.id FROM media.get_share_link_people(_user_id, _id) p
        LOOP
            _result := media.set_category_person(_user_id, _link.category_id, _person_id, FALSE);

            -- the first is refused if any is, so nothing has been changed yet
            IF _result <> 0 THEN
                RETURN 1;
            END IF;
        END LOOP;
    END IF;

    UPDATE media.share_link sl
    SET revoked_at = NOW()
    WHERE sl.id = _id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'category.revoke_link', 'category', _link.category_id, JSONB_BUILD_OBJECT('linkId', _id, 'label', _link.label));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.revoke_share_link
    TO maw_media;
