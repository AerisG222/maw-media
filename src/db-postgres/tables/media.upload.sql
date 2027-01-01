-- the files people send, one row for each.  the file itself is at
-- /media-upload/{user_id}/{year}/{date}/{id}/original, or 'part' next to that while it arrives.  the
-- date is the one in the id: see docs/content-management.md, section 5.1
--
--   uploading   not all of it is here
--   checking    it is, and is being hashed.  apart from uploading, as that takes minutes for a
--               large one
--   received    kept.  what is made of it is up to media.processing_task
--   duplicate   the same person had the same file in the same category, so this one was deleted.
--               the row stays until they put it away, so that they are told
--   refused     not kept, for the reason given: 'incomplete', or 'unreadable' when it turned out to be
--               nothing that can be shown
--
-- the row is what the api goes by, except for how much has arrived: that is the size of the file,
-- and received_bytes only what it was after the last request that ended well.
CREATE TABLE IF NOT EXISTS media.upload (
    id UUID NOT NULL,
    user_id UUID NOT NULL,
    category_id UUID NOT NULL,
    status TEXT NOT NULL DEFAULT 'uploading',
    reason TEXT,
    -- exactly as sent, in any language.  never part of a path
    file_name TEXT NOT NULL,
    file_size BIGINT NOT NULL,
    -- when it was last changed, by the device it came from
    file_modified TIMESTAMPTZ,
    received_bytes BIGINT NOT NULL DEFAULT 0,
    -- worked out here, never taken from whoever sent it
    sha256 BYTEA,
    -- where it came from.  nothing but 'upload' so far: the others are for importing from other
    -- services (section 5.5), where what is not kept at the time is lost
    source TEXT NOT NULL DEFAULT 'upload',
    source_id TEXT,
    source_metadata JSONB,
    -- what was made of it
    media_id UUID,
    created TIMESTAMPTZ NOT NULL,
    modified TIMESTAMPTZ NOT NULL,

    CONSTRAINT pk_media_upload
    PRIMARY KEY (id),

    CONSTRAINT ck_media_upload$status
    CHECK (status IN ('uploading', 'checking', 'received', 'duplicate', 'refused')),

    CONSTRAINT ck_media_upload$received
    CHECK (status <> 'received' OR sha256 IS NOT NULL),

    CONSTRAINT ck_media_upload$size
    CHECK (file_size > 0 AND received_bytes BETWEEN 0 AND file_size),

    CONSTRAINT fk_media_upload$media_user
    FOREIGN KEY (user_id)
    REFERENCES media.user(id),

    CONSTRAINT fk_media_upload$media_category
    FOREIGN KEY (category_id)
    REFERENCES media.category(id),

    CONSTRAINT fk_media_upload$media_media
    FOREIGN KEY (media_id)
    REFERENCES media.media(id)
);

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'upload'
            AND indexname = 'uq_media_upload$user_id$category_id$sha256'
    )
    THEN
        -- the same file is kept once in each category, for each person.  this is what decides it,
        -- so sending one from a phone and a laptop at once still keeps one
        CREATE UNIQUE INDEX uq_media_upload$user_id$category_id$sha256
        ON media.upload(user_id, category_id, sha256)
        WHERE status = 'received';
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'upload'
            AND indexname = 'uq_media_upload$user_id$source$source_id'
    )
    THEN
        CREATE UNIQUE INDEX uq_media_upload$user_id$source$source_id
        ON media.upload(user_id, source, source_id)
        WHERE source_id IS NOT NULL;
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'upload'
            AND indexname = 'ix_media_upload$user_id$file_name'
    )
    THEN
        -- somebody's own, and whether they have sent one before
        CREATE INDEX ix_media_upload$user_id$file_name
        ON media.upload(user_id, file_name);
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'upload'
            AND indexname = 'ix_media_upload$unfinished'
    )
    THEN
        -- what the api goes through every hour, which is next to none of them
        CREATE INDEX ix_media_upload$unfinished
        ON media.upload(status, modified)
        WHERE status IN ('uploading', 'checking');
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'upload'
            AND indexname = 'ix_media_upload$media_id'
    )
    THEN
        -- for the original of a photo, and to have it follow the photo to another category
        CREATE INDEX ix_media_upload$media_id
        ON media.upload(media_id)
        WHERE media_id IS NOT NULL;
    END IF;
END
$$;

-- 2027-01-01 - begin - the second copy of each, outside the server
-- archived is when it was made, and stays whatever becomes of the category or the photo, as the copy
-- does.  archive_error is why it was not, the last time that was tried.  which ones it is for is up to
-- views/media.upload_to_archive.sql
ALTER TABLE media.upload
    ADD COLUMN IF NOT EXISTS archived TIMESTAMPTZ;

ALTER TABLE media.upload
    ADD COLUMN IF NOT EXISTS archive_error TEXT;

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'upload'
            AND indexname = 'ix_media_upload$unarchived'
    )
    THEN
        -- asked for every few minutes, and next to none of them
        CREATE INDEX ix_media_upload$unarchived
        ON media.upload(media_id)
        WHERE archived IS NULL AND media_id IS NOT NULL;
    END IF;
END
$$;
-- 2027-01-01 - end - the second copy of each, outside the server

GRANT SELECT, INSERT, UPDATE, DELETE
ON media.upload
TO maw_media;
