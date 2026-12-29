-- turns off a view only link, for good.  by anybody who may share the category, whoever made
-- the link: see media.get_share_links.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.revoke_share_link
(
    _user_id UUID,
    _id UUID
)
RETURNS INTEGER
AS $$
DECLARE
    _link media.share_link%ROWTYPE;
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
