-- makes a link that lets one person in, for the caller to send.  good for 7 days.
--
-- _group_id and _email may be null: see media.invitation.
--
-- no more than 20 can be waiting at a time, so that an account somebody else got hold of
-- cannot let in a crowd.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.create_invitation
(
    _user_id UUID,
    _id UUID,
    _token_hash BYTEA,
    _group_id UUID,
    _email TEXT
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.get_can_invite(_user_id, NULL) THEN
        RAISE NOTICE 'user % may not invite anybody', _user_id;
        RETURN 1;
    END IF;

    IF NOT media.get_can_invite(_user_id, _group_id) THEN
        RAISE NOTICE 'user % may not invite anybody to group %', _user_id, _group_id;
        RETURN 2;
    END IF;

    -- so that two made at once are both counted
    PERFORM 1 FROM media.user u WHERE u.id = _user_id FOR NO KEY UPDATE;

    IF
    (
        SELECT COUNT(1)
        FROM media.invitation i
        WHERE i.created_by = _user_id
            AND i.accepted_at IS NULL
            AND i.revoked_at IS NULL
            AND i.expires > NOW()
    ) >= 20
    THEN
        RAISE NOTICE 'user % has too many invitations waiting', _user_id;
        RETURN 19;
    END IF;

    INSERT INTO media.invitation (id, token_hash, group_id, email, created, created_by, expires)
    VALUES (_id, _token_hash, _group_id, NULLIF(TRIM(_email), ''), NOW(), _user_id, NOW() + INTERVAL '7 days');

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'invitation.create',
        'invitation',
        _id,
        JSONB_BUILD_OBJECT
        (
            'group', (SELECT JSONB_BUILD_OBJECT('id', g.id, 'name', g.name) FROM media.group g WHERE g.id = _group_id),
            'email', NULLIF(TRIM(_email), '')
        )
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.create_invitation
    TO maw_media;
