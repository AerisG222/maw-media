-- makes a link that shows one category to anyone who has it: see media.share_link.
--
-- _label and _expires may be null.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.create_share_link
(
    _user_id UUID,
    _id UUID,
    _category_id UUID,
    _token_hash BYTEA,
    _token_encrypted BYTEA,
    _label TEXT,
    _expires TIMESTAMPTZ
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.can_change_category(_user_id, _category_id, 'category:share') THEN
        RAISE NOTICE 'user % may not share category %', _user_id, _category_id;
        RETURN 2;
    END IF;

    IF _expires <= NOW() THEN
        RAISE NOTICE 'the link would have ended already, at %', _expires;
        RETURN 22;
    END IF;

    INSERT INTO media.share_link (id, category_id, token_hash, token_encrypted, label, created, created_by, expires)
    VALUES (_id, _category_id, _token_hash, _token_encrypted, NULLIF(TRIM(_label), ''), NOW(), _user_id, _expires);

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'category.create_link',
        'category',
        _category_id,
        JSONB_BUILD_OBJECT('linkId', _id, 'label', NULLIF(TRIM(_label), ''), 'expires', _expires)
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.create_share_link
    TO maw_media;
