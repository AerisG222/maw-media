-- a task is done, and these are the files.  false when it is no longer theirs, and nothing changed.
--
-- the first stage makes the photo or video itself, as _media_id, and puts it in the category the file
-- was uploaded to, or has it wait there for approval: media.add_category_media decides, as when
-- somebody adds a photo there is already.  it also makes the tasks for _next_stages, which are those
-- there is something to make in.
--
-- should the category no longer take it, because whoever uploaded it may not add to it any more, it
-- is theirs all the same, in no category, where they find it (media.get_unfiled_media).
--
-- _files: scale, path, isPoster, width, height, bytes.  the api has checked them, and moved them there.
CREATE OR REPLACE FUNCTION media.complete_processing_task
(
    _claim_id UUID,
    _media_id UUID,
    _media_type TEXT,
    _taken TIMESTAMPTZ,
    _duration REAL,
    _metadata JSONB,
    _files JSONB,
    _next_stages SMALLINT[]
)
RETURNS BOOLEAN
AS $$
DECLARE
    _task media.processing_task;
    _upload media.upload;
    _status INTEGER;
BEGIN
    -- the upload before the task, as deleting an upload does
    PERFORM 1
    FROM media.upload up
    WHERE up.id = (SELECT t.upload_id FROM media.processing_task t WHERE t.claim_id = _claim_id)
    FOR UPDATE;

    SELECT t.* INTO _task
    FROM media.processing_task t
    WHERE t.claim_id = _claim_id
        AND t.status = 'claimed'
    FOR UPDATE;

    IF NOT FOUND THEN
        RETURN FALSE;
    END IF;

    IF _task.media_id IS NULL THEN
        SELECT up.* INTO _upload FROM media.upload up WHERE up.id = _task.upload_id;

        INSERT INTO media.media (id, type_id, created, created_by, modified, modified_by, duration, metadata, owner_id)
        SELECT
            _media_id,
            (SELECT ty.id FROM media.type ty WHERE ty.code = _media_type),
            _taken,
            _upload.user_id,
            NOW(),
            _upload.user_id,
            _duration,
            _metadata,
            -- what an admin uploads to the library is the library's, as what the publisher adds is.
            -- anybody else's stays theirs, wherever they put it
            CASE WHEN c.owner_id IS NULL AND media.get_is_admin(_upload.user_id) THEN NULL ELSE _upload.user_id END
        FROM media.category c
        WHERE c.id = _upload.category_id;
    ELSIF _task.media_id <> _media_id THEN
        RAISE EXCEPTION 'claim % is for media %, not %', _claim_id, _task.media_id, _media_id;
    END IF;

    INSERT INTO media.file (id, media_id, type_id, scale_id, width, height, bytes, path)
    SELECT
        UUIDV7(),
        _media_id,
        (SELECT ty.id FROM media.type ty WHERE ty.code = CASE WHEN f."isPoster" THEN 'video-poster' ELSE _media_type END),
        s.id,
        f.width,
        f.height,
        f.bytes,
        f.path
    FROM JSONB_TO_RECORDSET(_files) AS f(scale TEXT, path TEXT, "isPoster" BOOLEAN, width INTEGER, height INTEGER, bytes BIGINT)
    LEFT OUTER JOIN media.scale s
        ON s.code = f.scale
    ON CONFLICT (media_id, type_id, scale_id)
    DO UPDATE SET
        width = EXCLUDED.width,
        height = EXCLUDED.height,
        bytes = EXCLUDED.bytes,
        path = EXCLUDED.path;

    UPDATE media.processing_task t
    SET status = 'done',
        media_id = _media_id,
        error = NULL,
        finished = NOW()
    WHERE t.id = _task.id;

    IF _task.media_id IS NULL THEN
        UPDATE media.upload up
        SET media_id = _media_id,
            modified = NOW()
        WHERE up.id = _upload.id;

        INSERT INTO media.processing_task (upload_id, media_id, user_id, stage)
        SELECT _upload.id, _media_id, _task.user_id, n.stage
        FROM UNNEST(_next_stages) AS n(stage);

        -- after its files, as its address is made from their name
        _status := media.add_category_media(_upload.user_id, _upload.category_id, ARRAY[_media_id]);

        IF _status <> 0 THEN
            RAISE NOTICE 'media % is in no category, as category % did not take it: %', _media_id, _upload.category_id, _status;

            -- the library's has nobody who would find it there
            UPDATE media.media m
            SET owner_id = _upload.user_id
            WHERE m.id = _media_id;
        END IF;
    ELSE
        -- clients that sync go by this
        UPDATE media.category c
        SET modified = NOW()
        FROM media.category_media cm
        WHERE cm.media_id = _media_id
            AND c.id = cm.category_id;
    END IF;

    RETURN TRUE;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.complete_processing_task
    TO maw_media;
