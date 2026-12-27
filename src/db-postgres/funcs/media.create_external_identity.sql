-- remembers somebody who signs in for the first time, who then waits to be let in.
--
-- 2026-12-27 - it never looks for a user with the same email.  it used to, and gave the
-- sign-in to whoever that was, so an unknown account became an existing user, admin and
-- all.  a verified email says who controls the address today, not that they are who
-- controlled it before: a domain lapses, or another provider vouches for the same address.
-- what identifies a person is the external id, which is never reused.
--
-- somebody set up ahead of time uses a link instead: media.use_sign_in_token.  see
-- docs/content-management.md, section 3.10
CREATE OR REPLACE FUNCTION media.create_external_identity
(
    _external_id TEXT,
    _name TEXT,
    _email TEXT,
    _email_verified BOOLEAN,
    _given_name TEXT,
    _surname TEXT,
    _picture TEXT
)
RETURNS TABLE
(
    external_id TEXT,
    external_profile_last_updated TIMESTAMPTZ,
    user_id UUID,
    user_last_updated TIMESTAMPTZ,
    is_admin BOOLEAN
)
AS $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
        FROM media.external_identity ei
        WHERE ei.external_id = _external_id
    ) THEN
        INSERT INTO media.external_identity
        (
            external_id,
            created,
            modified,
            name,
            email,
            email_verified,
            given_name,
            surname,
            picture
        )
        VALUES
        (
            _external_id,
            NOW(),
            NOW(),
            _name,
            _email,
            _email_verified,
            _given_name,
            _surname,
            _picture
        );
    END IF;

    RETURN QUERY
        SELECT *
        FROM media.get_user_state(_external_id);
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
   ON FUNCTION media.create_external_identity
   TO maw_media;
