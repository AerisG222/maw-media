-- what is to be made of files, for programs outside the api to do: see docs/content-management.md,
-- section 5.2.  they ask the api for work and send back what they made.
--
-- a file has one task for each stage.  the first is made when it has been uploaded, and the others
-- once that one is done, as only then is it known what the file is, and so what there is to make.
--
--   stage 1   preview: small sizes, so that it shows in the app
--   stage 2   view: large enough to look at
--   stage 3   play: a video, small
--   stage 4   rest: everything larger
--
-- the numbers are the order they are done in, whoever they belong to: nothing of a later stage
-- while an earlier one waits.  what exactly each makes is MawMedia.Processing's to know (ScalePlan).
--
--   waiting   for somebody to do it, from available_at on
--   claimed   somebody is.  the claim is what they show for it, and only good while this has it.
--             it ends at available_at unless renewed, after which anybody may claim it again
--   done
--   failed    given up on, after some attempts.  an admin has to look
CREATE TABLE IF NOT EXISTS media.processing_task (
    id UUID NOT NULL DEFAULT UUIDV7(),
    -- what it is for: a file somebody uploaded, or a photo there is already.  both, once a photo has
    -- been made of an upload.  the library's were never uploaded, and have only the latter
    upload_id UUID,
    media_id UUID,
    -- whose it is, so that people take turns.  null for the library's
    user_id UUID,
    stage SMALLINT NOT NULL,
    status TEXT NOT NULL DEFAULT 'waiting',
    available_at TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    claim_id UUID,
    claimed_at TIMESTAMPTZ,
    -- which program, by the name it goes by.  only for admins to read
    claimed_by TEXT,
    attempts INTEGER NOT NULL DEFAULT 0,
    -- why the last attempt did not work
    error TEXT,
    created TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    finished TIMESTAMPTZ,

    CONSTRAINT pk_media_processing_task
    PRIMARY KEY (id),

    CONSTRAINT ck_media_processing_task$subject
    CHECK (upload_id IS NOT NULL OR media_id IS NOT NULL),

    CONSTRAINT ck_media_processing_task$stage
    CHECK (stage BETWEEN 1 AND 4),

    CONSTRAINT ck_media_processing_task$status
    CHECK (status IN ('waiting', 'claimed', 'done', 'failed')),

    CONSTRAINT ck_media_processing_task$claimed
    CHECK (status <> 'claimed' OR (claim_id IS NOT NULL AND claimed_at IS NOT NULL)),

    -- somebody who throws away what they uploaded throws away the work on it
    CONSTRAINT fk_media_processing_task$media_upload
    FOREIGN KEY (upload_id)
    REFERENCES media.upload(id)
    ON DELETE CASCADE,

    CONSTRAINT fk_media_processing_task$media_media
    FOREIGN KEY (media_id)
    REFERENCES media.media(id),

    CONSTRAINT fk_media_processing_task$media_user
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
            AND tablename = 'processing_task'
            AND indexname = 'uq_media_processing_task$upload_id$stage'
    )
    THEN
        CREATE UNIQUE INDEX uq_media_processing_task$upload_id$stage
        ON media.processing_task(upload_id, stage)
        WHERE upload_id IS NOT NULL;
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'processing_task'
            AND indexname = 'uq_media_processing_task$claim_id'
    )
    THEN
        CREATE UNIQUE INDEX uq_media_processing_task$claim_id
        ON media.processing_task(claim_id)
        WHERE claim_id IS NOT NULL;
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'processing_task'
            AND indexname = 'ix_media_processing_task$unfinished'
    )
    THEN
        -- asked every few seconds, and nearly all of them are done
        CREATE INDEX ix_media_processing_task$unfinished
        ON media.processing_task(stage, available_at)
        WHERE status IN ('waiting', 'claimed');
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'processing_task'
            AND indexname = 'ix_media_processing_task$user_id$claimed_at'
    )
    THEN
        -- whose turn it is
        CREATE INDEX ix_media_processing_task$user_id$claimed_at
        ON media.processing_task(user_id, claimed_at);
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'processing_task'
            AND indexname = 'ix_media_processing_task$media_id'
    )
    THEN
        CREATE INDEX ix_media_processing_task$media_id
        ON media.processing_task(media_id)
        WHERE media_id IS NOT NULL;
    END IF;
END
$$;

-- what was uploaded before there was this table.  media.finish_upload does it for the rest
INSERT INTO media.processing_task (upload_id, user_id, stage)
SELECT up.id, up.user_id, 1
FROM media.upload up
WHERE up.status = 'received'
    AND up.media_id IS NULL
    AND NOT EXISTS (SELECT 1 FROM media.processing_task t WHERE t.upload_id = up.id)
ORDER BY up.created, up.id;

GRANT SELECT, INSERT, UPDATE, DELETE
ON media.processing_task
TO maw_media;
