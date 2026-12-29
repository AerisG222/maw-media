-- changes the label of a view only link and when it ends, null for never.  its address stays
-- the same, so nobody needs a new one, and one that has ended works again.
--
-- not one that was turned off, which is final.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.update_share_link
(
    _user_id UUID,
    _id UUID,
    _label TEXT,
    _expires TIMESTAMPTZ
)
RETURNS INTEGER
AS $$
DECLARE
    _link media.share_link%ROWTYPE;
    _new_label TEXT = NULLIF(TRIM(_label), '');
BEGIN
    SELECT sl.*
    INTO _link
    FROM media.share_link sl
    WHERE sl.id = _id
        AND sl.revoked_at IS NULL
    FOR UPDATE;

    IF NOT FOUND OR NOT media.can_change_category(_user_id, _link.category_id, 'category:share') THEN
        RAISE NOTICE 'user % has no link % to change', _user_id, _id;
        RETURN 2;
    END IF;

    -- one that has ended can still be given another label
    IF _expires <= NOW() AND _expires IS DISTINCT FROM _link.expires THEN
        RAISE NOTICE 'the link would have ended already, at %', _expires;
        RETURN 22;
    END IF;

    IF (_link.label, _link.expires) IS NOT DISTINCT FROM (_new_label, _expires) THEN
        RETURN 0;
    END IF;

    UPDATE media.share_link sl
    SET label = _new_label,
        expires = _expires
    WHERE sl.id = _id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'category.update_link',
        'category',
        _link.category_id,
        JSONB_BUILD_OBJECT
        (
            'linkId', _id,
            'from', JSONB_BUILD_OBJECT('label', _link.label, 'expires', _link.expires),
            'to', JSONB_BUILD_OBJECT('label', _new_label, 'expires', _expires)
        )
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.update_share_link
    TO maw_media;
