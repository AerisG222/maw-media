CREATE TABLE IF NOT EXISTS media.category_media (
    category_id UUID NOT NULL,
    media_id UUID NOT NULL,
    slug TEXT NOT NULL,
    is_teaser BOOLEAN NOT NULL,
    created TIMESTAMPTZ NOT NULL,
    created_by UUID NOT NULL,
    modified TIMESTAMPTZ NOT NULL,
    modified_by UUID NOT NULL,

    CONSTRAINT pk_media_category_media
    PRIMARY KEY (category_id, media_id),

    CONSTRAINT uq_media_category_media$category_id$slug
    UNIQUE(category_id, slug),

    CONSTRAINT fk_media_category_media$media_category
    FOREIGN KEY (category_id)
    REFERENCES media.category(id),

    CONSTRAINT fk_media_category_media$media
    FOREIGN KEY (media_id)
    REFERENCES media.media(id),

    CONSTRAINT fk_media_category_media$media_user$created
    FOREIGN KEY (created_by)
    REFERENCES media.user(id),

    CONSTRAINT fk_media_category_media$media_user$modified
    FOREIGN KEY (modified_by)
    REFERENCES media.user(id)
);

-- 2025-11-04 - begin - add slug
ALTER TABLE media.category_media
    ADD COLUMN IF NOT EXISTS slug TEXT;

DO
$$
BEGIN
    IF EXISTS
    (
        SELECT 1
        FROM media.category_media
        WHERE slug IS NULL
    )
    THEN

        WITH
        a AS
        (
            SELECT
                cm.category_id,
                cm.media_id,
                regexp_replace(lower(f.path), '.*\/', '') AS slug
            FROM media.media m
            INNER JOIN media.category_media cm ON cm.media_id = m.id
            INNER JOIN media.file f ON f.media_id = m.id
            INNER JOIN media.scale s ON s.id = f.scale_id AND s.code = 'src'
        ),
        b AS
        (
            SELECT
                category_id,
                media_id,
                regexp_replace(slug, '(.3gp$|.avi$|.flv$|.m4v$|.mkv$|.mov$|.mp4$|.mpeg$|.mpg$|.vob$|.nef$|.dng$|.avif$|.heic$|.jpg$|.png$)', '') AS slug
            FROM a
        ),
        c AS ( SELECT category_id, media_id, replace(slug, ' ', '-')  AS slug FROM b ),
        d AS ( SELECT category_id, media_id, replace(slug, '_', '-')  AS slug FROM c ),
        e AS ( SELECT category_id, media_id, replace(slug, '.', '')   AS slug FROM d ),
        f AS ( SELECT category_id, media_id, replace(slug, '--', '-') AS slug FROM e ),
        g AS ( SELECT category_id, media_id, replace(slug, '--', '-') AS slug FROM f ),
        h AS ( SELECT category_id, media_id, replace(slug, '--', '-') AS slug FROM g ),
        i AS ( SELECT category_id, media_id, replace(slug, '(', '-')  AS slug FROM h ),
        j AS ( SELECT category_id, media_id, replace(slug, ')', '')   AS slug FROM i )
        UPDATE media.category_media cm
            SET slug = j.slug
        FROM j
        WHERE
            cm.category_id = j.category_id
            AND
            cm.media_id = j.media_id;

    END IF;
END
$$;

ALTER TABLE media.category_media
    ALTER COLUMN slug SET NOT NULL;

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_constraint
        WHERE
            conname = 'uq_media_category_media$category_id$slug'
            AND
            conrelid = 'media.category_media'::regclass
    )
    THEN

        ALTER TABLE media.category_media
            ADD CONSTRAINT uq_media_category_media$category_id$slug
            UNIQUE(category_id, slug);

    END IF;
END
$$;
-- 2025-11-04 - end - add slug

-- 2026-09-20 - begin - index the media side of the pair
--
-- the primary key is (category_id, media_id), which answers "what is in this
-- category" and nothing else: a btree can only be read from its leading column,
-- so every lookup that arrives holding a media id - and there are a lot of them -
-- scanned all 168,818 rows instead.
--
-- this table is where visibility is decided, so that scan was not confined to the
-- functions that obviously join it.  media.user_media and media.user_face are
-- built on it, and a question as small as "may this caller read this one file"
-- went through the whole table.  measured on the dev restore, media.get_media_file
-- by path fell from 238ms to 5ms and media.get_user_can_view_face from 178ms to
-- 4ms - and the first of those is per thumbnail on a cold cache, so a grid of 50
-- was paying around eleven seconds of database time to authorize itself.
--
-- it also covers the reverse direction generally: media.get_media,
-- media.get_metadata, media.get_comments, media.get_media_faces and
-- media.get_place_cover_candidate all filter by media id.
DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'category_media'
            -- the second has replaced it since, see 2026-12-31
            AND indexname IN ('ix_media_category_media$media_id', 'uq_media_category_media$media_id')
    )
    THEN

        CREATE INDEX ix_media_category_media$media_id
        ON media.category_media(media_id);

    END IF;
END
$$;
-- 2026-09-20 - end - index the media side of the pair

-- 2026-12-22 - begin - at most one teaser per category
--
-- every category listing joins on is_teaser and takes one tile per category, so a
-- second teaser returns the category's rows twice and leaves which photo is shown to
-- chance.  one category had two: media published into it later brought a teaser of
-- its own.  the first teaser is kept, being the one the category was published with.
--
-- at most one, not exactly one - a partial index cannot require a row - and
-- media.set_category_teaser clears the old teaser before setting the new for this
-- reason: the index is checked per row, not at the end of the transaction.
DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'category_media'
            AND indexname = 'uq_media_category_media$category_id$teaser'
    )
    THEN

        WITH teasers AS
        (
            SELECT
                cm.category_id,
                cm.media_id,
                ROW_NUMBER() OVER (
                    PARTITION BY cm.category_id
                    ORDER BY cm.created, cm.slug
                ) AS position
            FROM media.category_media cm
            WHERE cm.is_teaser
        )
        UPDATE media.category_media cm
        SET is_teaser = FALSE
        FROM teasers t
        WHERE t.position > 1
            AND cm.category_id = t.category_id
            AND cm.media_id = t.media_id;

        CREATE UNIQUE INDEX uq_media_category_media$category_id$teaser
        ON media.category_media(category_id)
        WHERE is_teaser;

    END IF;
END
$$;
-- 2026-12-22 - end - at most one teaser per category

-- 2026-12-31 - begin - a photo is in one category at most
--
-- as all of them were by then.  otherwise whose a photo is, who sees it and what a restriction
-- means would each have to be answered for several categories at once.  the same photo in
-- another category is a copy.  see docs/content-management.md, section 5.1.
--
-- does what the plain index did as well, so that one goes.  should this ever fail, the error
-- names a photo that is in two, and somebody has to choose.
DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'category_media'
            AND indexname = 'uq_media_category_media$media_id'
    )
    THEN

        CREATE UNIQUE INDEX uq_media_category_media$media_id
        ON media.category_media(media_id);

    END IF;
END
$$;

DROP INDEX IF EXISTS media.ix_media_category_media$media_id;
-- 2026-12-31 - end - a photo is in one category at most

GRANT SELECT, INSERT, UPDATE, DELETE
ON media.category_media
TO maw_media;
