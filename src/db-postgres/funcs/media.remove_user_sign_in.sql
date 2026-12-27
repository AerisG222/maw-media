-- removes one of somebody else's sign-ins, such as one that is no longer theirs.  it may be
-- the last: they are then sent a link.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.remove_user_sign_in
(
    _user_id UUID,
    _target_user_id UUID,
    _external_id TEXT
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RAISE NOTICE 'user % may not manage users', _user_id;
        RETURN 1;
    END IF;

    PERFORM 1 FROM media.user u WHERE u.id = _target_user_id FOR UPDATE;

    IF NOT FOUND THEN
        RAISE NOTICE 'there is no user %', _target_user_id;
        RETURN 2;
    END IF;

    IF _user_id = _target_user_id THEN
        RAISE NOTICE 'user % may not change their own access', _user_id;
        RETURN 3;
    END IF;

    IF NOT media.can_manage_user(_user_id, _target_user_id) THEN
        RAISE NOTICE 'user % may not manage user %', _user_id, _target_user_id;
        RETURN 4;
    END IF;

    RETURN media.remove_sign_in(_user_id, _target_user_id, _external_id);
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.remove_user_sign_in
    TO maw_media;
