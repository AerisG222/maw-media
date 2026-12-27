CREATE TABLE IF NOT EXISTS media.external_identity (
    external_id TEXT NOT NULL,
    user_id UUID,
    created TIMESTAMPTZ NOT NULL,
    modified TIMESTAMPTZ NOT NULL,
    name TEXT NOT NULL,
    email TEXT NOT NULL,
    email_verified BOOLEAN,
    given_name TEXT,
    surname TEXT,
    picture TEXT,

    CONSTRAINT pk_media_external_identity
    PRIMARY KEY (external_id),

    CONSTRAINT fk_media_external_identity$user
    FOREIGN KEY (user_id)
    REFERENCES media.user(id)
);

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'external_identity'
            AND indexname = 'ix_media_external_identity$user_id'
    )
    THEN

        CREATE INDEX ix_media_external_identity$user_id
        ON media.external_identity(user_id);

    END IF;
END
$$;

-- 2026-12-27 - begin - turning a sign-in away
--
-- a sign-in nobody has let in stays in the pending list, and this takes it off without
-- forgetting it: deleting the row would only bring it back, as a new one, the next time
-- the person opened the site.  letting it in later clears these.
ALTER TABLE media.external_identity
ADD COLUMN IF NOT EXISTS rejected_at TIMESTAMPTZ;

ALTER TABLE media.external_identity
ADD COLUMN IF NOT EXISTS rejected_by UUID;

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_constraint
        WHERE conrelid = 'media.external_identity'::regclass
            AND conname = 'fk_media_external_identity$media_user$rejected_by'
    )
    THEN
        ALTER TABLE media.external_identity
        ADD CONSTRAINT fk_media_external_identity$media_user$rejected_by
        FOREIGN KEY (rejected_by)
        REFERENCES media.user(id);
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_constraint
        WHERE conrelid = 'media.external_identity'::regclass
            AND conname = 'ck_media_external_identity$rejected_at'
    )
    THEN
        ALTER TABLE media.external_identity
        ADD CONSTRAINT ck_media_external_identity$rejected_at
        CHECK (rejected_at IS NULL OR user_id IS NULL);
    END IF;
END
$$;
-- 2026-12-27 - end - turning a sign-in away

-- 2026-12-27 - begin - sign-ins the user has not confirmed
--
-- set when a sign-in is added to somebody who already had one, however that came about.
-- they are told of it when they next sign in another way, and it is cleared when they say
-- it was them.  until then it signs in like any other, but may not add, confirm or remove
-- another: somebody who got their own account added could otherwise hide that, or shut the
-- person out.
ALTER TABLE media.external_identity
ADD COLUMN IF NOT EXISTS unconfirmed BOOLEAN NOT NULL DEFAULT FALSE;
-- 2026-12-27 - end - sign-ins the user has not confirmed

GRANT SELECT, INSERT, UPDATE, DELETE
ON media.external_identity
TO maw_media;
