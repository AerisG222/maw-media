-- who may see things: a category is shared with groups, and a photo can be restricted
-- to some of them.  a group says nothing about what its members may *do*.
--
-- 2026-12-27 - begin - rename role to group
--
-- these four tables were role, user_role, category_role and media_role until now.
-- they only ever said who may *see*, and the word "role" is wanted for what somebody
-- may *do*: see docs/content-management.md, section 3.3.
--
-- before any CREATE TABLE below or in the three files that follow, or the deploy would
-- make empty tables beside the real ones.  guarded on media.group not existing yet, and
-- not only on media.role existing: a new media.role is planned, and without the guard
-- the next deploy would try to rename that one.
--
-- constraints go by pattern so the ones postgres names itself (not null) come too, and
-- a migrated database ends up the same as a new one.  renaming a primary key renames
-- its index, which matters: index names are unique in a schema, so a new media.role
-- could not have pk_media_role while this one still did.
DO
$$
DECLARE
    _table TEXT;
    _constraint TEXT;
BEGIN
    IF to_regclass('media.role') IS NOT NULL AND to_regclass('media.group') IS NULL THEN

        ALTER TABLE media.role RENAME TO "group";
        ALTER TABLE media.user_role RENAME TO user_group;
        ALTER TABLE media.category_role RENAME TO category_group;
        ALTER TABLE media.media_role RENAME TO media_group;

        ALTER TABLE media.user_group RENAME COLUMN role_id TO group_id;
        ALTER TABLE media.category_group RENAME COLUMN role_id TO group_id;
        ALTER TABLE media.media_group RENAME COLUMN role_id TO group_id;

        FOR _table, _constraint IN
            SELECT t.relname, c.conname
            FROM pg_catalog.pg_constraint c
            INNER JOIN pg_catalog.pg_class t
                ON t.oid = c.conrelid
            WHERE t.relnamespace = 'media'::regnamespace
                AND t.relname IN ('group', 'user_group', 'category_group', 'media_group')
                AND c.conname LIKE '%role%'
        LOOP
            EXECUTE format(
                'ALTER TABLE media.%I RENAME CONSTRAINT %I TO %I',
                _table,
                _constraint,
                replace(_constraint, 'role', 'group')
            );
        END LOOP;

        -- their replacements are media.*_groups.  dropped here, once, rather than in
        -- those files on every deploy: the coming media.role will want these names
        DROP FUNCTION IF EXISTS media.get_roles(UUID);
        DROP FUNCTION IF EXISTS media.get_category_roles(UUID, UUID);
        DROP FUNCTION IF EXISTS media.set_category_roles(UUID, UUID, TEXT[]);
        DROP FUNCTION IF EXISTS media.get_media_roles(UUID, UUID);
        DROP FUNCTION IF EXISTS media.set_media_roles(UUID, UUID[], TEXT[]);
        DROP FUNCTION IF EXISTS media.clear_media_roles(UUID, UUID[]);

    END IF;
END
$$;
-- 2026-12-27 - end - rename role to group

CREATE TABLE IF NOT EXISTS media.group (
    id UUID NOT NULL,
    name TEXT NOT NULL,
    created TIMESTAMPTZ NOT NULL,
    created_by UUID NOT NULL,

    CONSTRAINT pk_media_group
    PRIMARY KEY (id),

    CONSTRAINT fk_media_group$media_user
    FOREIGN KEY (created_by)
    REFERENCES media.user(id)
);

-- 2026-12-27 - begin - groups can belong to somebody
--
-- null for a site group, which is every group so far: nothing sets an owner yet.  it
-- comes with the rename because it changes what a name means - one person's "friend" and
-- the site's 'friend' can both exist - and so why the api takes ids.
--
-- anything finding a group by name must therefore ask for owner_id IS NULL as well.
-- for 'admin' that is a security boundary: without it, somebody could make a group of
-- their own called admin and become one.  see media.get_is_admin.
ALTER TABLE media.group
ADD COLUMN IF NOT EXISTS owner_id UUID;

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_constraint
        WHERE conrelid = 'media.group'::regclass
            AND conname = 'fk_media_group$media_user$owner_id'
    )
    THEN
        ALTER TABLE media.group
        ADD CONSTRAINT fk_media_group$media_user$owner_id
        FOREIGN KEY (owner_id)
        REFERENCES media.user(id);
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'group'
            AND indexname = 'uq_media_group$owner_id$name'
    )
    THEN
        -- can not create unique constraint w/ an expression.  NULLS NOT DISTINCT so
        -- the names of site groups are unique too
        CREATE UNIQUE INDEX uq_media_group$owner_id$name
        ON media.group(owner_id, LOWER(TRIM(name))) NULLS NOT DISTINCT;
    END IF;
END
$$;

-- names were unique outright until now
ALTER TABLE media.group
DROP CONSTRAINT IF EXISTS uq_media_group$name;
-- 2026-12-27 - end - groups can belong to somebody

-- 2026-12-27 - begin - personal groups
--
-- a personal group has one person in it, its owner, and is how they see what they own:
-- media.user_media and media.user_category know only about groups, and teaching them about
-- owners as well would slow the busiest reads there are.  see media.ensure_personal_group,
-- which makes one when it is first needed.
--
-- nobody chooses these or is shown them: whatever lists groups to pick from, or replaces
-- the ones a category or photo has, leaves them out and leaves them alone.
ALTER TABLE media.group
ADD COLUMN IF NOT EXISTS kind TEXT NOT NULL DEFAULT 'normal';

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_constraint
        WHERE conrelid = 'media.group'::regclass
            AND conname = 'ck_media_group$kind'
    )
    THEN
        ALTER TABLE media.group
        ADD CONSTRAINT ck_media_group$kind
        CHECK (kind = 'normal' OR (kind = 'personal' AND owner_id IS NOT NULL));
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'group'
            AND indexname = 'uq_media_group$owner_id$personal'
    )
    THEN
        CREATE UNIQUE INDEX uq_media_group$owner_id$personal
        ON media.group(owner_id)
        WHERE kind = 'personal';

        -- so that nobody is refused a name by a group they are never shown
        DROP INDEX media.uq_media_group$owner_id$name;

        CREATE UNIQUE INDEX uq_media_group$owner_id$name
        ON media.group(owner_id, LOWER(TRIM(name))) NULLS NOT DISTINCT
        WHERE kind = 'normal';
    END IF;
END
$$;
-- 2026-12-27 - end - personal groups

GRANT SELECT, INSERT, UPDATE, DELETE
ON media.group
TO maw_media;
