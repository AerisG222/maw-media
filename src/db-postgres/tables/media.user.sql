CREATE TABLE IF NOT EXISTS media.user (
    id UUID NOT NULL,
    created TIMESTAMPTZ NOT NULL,
    modified TIMESTAMPTZ NOT NULL,
    name TEXT NOT NULL,
    email TEXT NOT NULL,
    email_verified BOOLEAN,
    given_name TEXT,
    surname TEXT,
    picture_url TEXT,

    CONSTRAINT pk_media_user
    PRIMARY KEY (id)
);

-- 2026-12-27 - begin - one user per email address
--
-- nothing enforced this, though media.create_external_identity looks up *the* user with
-- an address and would have taken either of two.  LOWER because addresses are typed by
-- hand here and reported by a provider there, and differ in case for the same mailbox.
--
-- this makes an address belong to one user.  it does not make it proof of who somebody
-- is - see media.create_external_identity.
DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'user'
            AND indexname = 'uq_media_user$email'
    )
    THEN

        -- can not create unique constraint w/ an expression
        CREATE UNIQUE INDEX uq_media_user$email
        ON media.user(LOWER(email));

    END IF;
END
$$;
-- 2026-12-27 - end - one user per email address

GRANT SELECT, INSERT, UPDATE, DELETE
ON media.user
TO maw_media;
