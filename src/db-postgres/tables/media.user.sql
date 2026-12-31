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

-- 2026-12-27 - begin - disabled users, and the primary admin
--
-- a disabled user is treated as one nobody has activated yet: media.get_user_state
-- withholds who they are, so every route and file refuses them.  what they made, and
-- the groups and roles they had, stay as they were.  users are never deleted, as too
-- much history points at them.
--
-- the primary admin is the one account nobody else may disable, demote or edit.  it is
-- set by hand, once - see docs/content-management.md, section 3.2.
ALTER TABLE media.user
ADD COLUMN IF NOT EXISTS disabled_at TIMESTAMPTZ;

ALTER TABLE media.user
ADD COLUMN IF NOT EXISTS disabled_by UUID;

ALTER TABLE media.user
ADD COLUMN IF NOT EXISTS is_primary_admin BOOLEAN NOT NULL DEFAULT FALSE;

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_constraint
        WHERE conrelid = 'media.user'::regclass
            AND conname = 'fk_media_user$media_user$disabled_by'
    )
    THEN
        ALTER TABLE media.user
        ADD CONSTRAINT fk_media_user$media_user$disabled_by
        FOREIGN KEY (disabled_by)
        REFERENCES media.user(id);
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_constraint
        WHERE conrelid = 'media.user'::regclass
            AND conname = 'ck_media_user$is_primary_admin'
    )
    THEN
        ALTER TABLE media.user
        ADD CONSTRAINT ck_media_user$is_primary_admin
        CHECK (NOT is_primary_admin OR disabled_at IS NULL);
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'user'
            AND indexname = 'uq_media_user$is_primary_admin'
    )
    THEN
        -- at most one: every row in this index has the same value
        CREATE UNIQUE INDEX uq_media_user$is_primary_admin
        ON media.user(is_primary_admin)
        WHERE is_primary_admin;
    END IF;
END
$$;
-- 2026-12-27 - end - disabled users, and the primary admin

-- 2026-12-27 - begin - tell clients that sync when to start over
--
-- when what this user may see last changed in a way that category.modified does not say: they
-- joined or left a group, or a category stopped being shared with them.  null if it never
-- has.  written by media.mark_access_changed only.
ALTER TABLE media.user
ADD COLUMN IF NOT EXISTS access_changed TIMESTAMPTZ;
-- 2026-12-27 - end - tell clients that sync when to start over

-- 2026-12-31 - begin - how much somebody may upload
--
-- in all, for whoever gets more or less than the api's setting.  null for everybody else.  admins
-- are not held to either: see media.get_upload_allowance
ALTER TABLE media.user
ADD COLUMN IF NOT EXISTS upload_allowance_bytes BIGINT;
-- 2026-12-31 - end - how much somebody may upload

GRANT SELECT, INSERT, UPDATE, DELETE
ON media.user
TO maw_media;
