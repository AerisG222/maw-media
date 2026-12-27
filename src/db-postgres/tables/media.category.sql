CREATE TABLE IF NOT EXISTS media.category (
    id UUID NOT NULL,
    name TEXT NOT NULL,
    slug TEXT NOT NULL,
    effective_date DATE NOT NULL,
    year SMALLINT GENERATED ALWAYS AS (CAST(EXTRACT(YEAR FROM effective_date) AS SMALLINT)) STORED,
    created TIMESTAMPTZ NOT NULL,
    created_by UUID NOT NULL,
    modified TIMESTAMPTZ NOT NULL,
    modified_by UUID NOT NULL,

    CONSTRAINT pk_media_category
    PRIMARY KEY (id),

    CONSTRAINT fk_media_category$media_user$created
    FOREIGN KEY (created_by)
    REFERENCES media.user(id),

    CONSTRAINT fk_media_category$media_user$modified
    FOREIGN KEY (modified_by)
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
            AND tablename = 'category'
            AND indexname = 'ix_media_category_effective_date'
    )
    THEN

        CREATE INDEX ix_media_category_effective_date
        ON media.category(effective_date);

    END IF;
END
$$;

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'category'
            AND indexname = 'ix_media_category_modified'
    )
    THEN

        CREATE INDEX ix_media_category_modified
        ON media.category(modified);

    END IF;
END
$$;

-- 2025-11-04 - begin - add slug
ALTER TABLE media.category
    ADD COLUMN IF NOT EXISTS slug TEXT,
    ADD COLUMN IF NOT EXISTS year SMALLINT GENERATED ALWAYS AS (CAST(EXTRACT(YEAR FROM effective_date) AS SMALLINT)) STORED;

DO
$$
BEGIN
    IF EXISTS
    (
        SELECT 1
        FROM media.category
        WHERE slug IS NULL
    )
    THEN

        WITH
            a AS ( SELECT id, year, REPLACE(LOWER(name), ' - ','-') AS slug FROM media.category),
            b AS ( SELECT id, year, REPLACE(slug, '''', '')         AS slug FROM a ),
            c AS ( SELECT id, year, REPLACE(slug, ' ', '-')         AS slug FROM b ),
            d AS ( SELECT id, year, REPLACE(slug, '(', '')          AS slug FROM c ),
            e AS ( SELECT id, year, REPLACE(slug, ')', '')          AS slug FROM d ),
            f AS ( SELECT id, year, REPLACE(slug, ')', '')          AS slug FROM e ),
            g AS ( SELECT id, year, REPLACE(slug, '&amp;', '')      AS slug FROM f ),
            h AS ( SELECT id, year, REPLACE(slug, '&', '')          AS slug FROM g ),
            i AS ( SELECT id, year, REPLACE(slug, '--', '-')        AS slug FROM h ),
            j AS ( SELECT id, year, REPLACE(slug, '.', '')          AS slug FROM i ),
            k AS ( SELECT id, year, REPLACE(slug, '!', '')          AS slug FROM j ),
            l AS ( SELECT id, year, REPLACE(slug, ',', '')          AS slug FROM k ),
            m AS ( SELECT id, year, REPLACE(slug, '#', '')          AS slug FROM l ),
            n AS ( SELECT id, year, REPLACE(slug, '?', '')          AS slug FROM m ),
            zz AS (
                SELECT
                    id,
                    year,
                    slug
                FROM n
            )
        UPDATE media.category c
            SET slug = zz.slug
        FROM zz
        WHERE c.id = zz.id;

    END IF;
END
$$;

ALTER TABLE media.category
    ALTER COLUMN slug SET NOT NULL;

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'category'
            AND indexname = 'uq_media_category$year$slug'
    )
    THEN

        -- can not create unique constraint w/ an expression
        CREATE UNIQUE INDEX uq_media_category$year$slug
        ON media.category(
            year,
            slug
        );

    END IF;
END
$$;
-- 2025-11-04 - end - add slug

-- 2026-12-27 - begin - categories can belong to somebody
--
-- null for one in the library, which is every category so far, and every one the publisher
-- makes: it does not name this column.  permissions such as category:edit reach the library
-- and nothing else; what somebody owns is changed by them and by admins
-- (media.can_change_category).
--
-- not filled in from created_by, which is history: the publisher has one account make
-- everything, so that would have given that account the whole library.
ALTER TABLE media.category
ADD COLUMN IF NOT EXISTS owner_id UUID;

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_constraint
        WHERE conrelid = 'media.category'::regclass
            AND conname = 'fk_media_category$media_user$owner_id'
    )
    THEN
        ALTER TABLE media.category
        ADD CONSTRAINT fk_media_category$media_user$owner_id
        FOREIGN KEY (owner_id)
        REFERENCES media.user(id);
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'category'
            AND indexname = 'ix_media_category$owner_id'
    )
    THEN
        -- partial, as nearly everything is the library's
        CREATE INDEX ix_media_category$owner_id
        ON media.category(owner_id)
        WHERE owner_id IS NOT NULL;
    END IF;
END
$$;
-- 2026-12-27 - end - categories can belong to somebody

-- 2026-12-27 - begin - hide where photos were taken
--
-- from everybody the category is shared with, but not its owner or the admins.  who may see
-- a location is media.user_located_media; docs/content-management.md, section 4.6.
ALTER TABLE media.category
ADD COLUMN IF NOT EXISTS hide_locations BOOLEAN NOT NULL DEFAULT FALSE;
-- 2026-12-27 - end - hide where photos were taken

GRANT SELECT, INSERT, UPDATE
ON media.category
TO maw_media;
