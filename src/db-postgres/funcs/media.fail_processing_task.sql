-- a task could not be done.  what became of it:
--
--   waiting   it is tried again, after a minute at first and longer each time, as whatever is wrong
--             may be over by then
--   failed    it was tried _max_attempts times
--   refused   with _refuse: the file is nothing that can be shown, however often it is tried.  only
--             the first stage finds that out.  the upload is refused, and the api deletes the file
--   null      it is no longer theirs
CREATE OR REPLACE FUNCTION media.fail_processing_task
(
    _claim_id UUID,
    _error TEXT,
    _refuse BOOLEAN,
    _max_attempts INTEGER
)
RETURNS TEXT
AS $$
DECLARE
    _upload_id UUID;
    _status TEXT;
BEGIN
    -- the upload before the task, as deleting an upload does
    SELECT t.upload_id INTO _upload_id
    FROM media.processing_task t
    WHERE t.claim_id = _claim_id;

    PERFORM 1 FROM media.upload up WHERE up.id = _upload_id FOR UPDATE;

    IF _refuse THEN
        DELETE FROM media.processing_task t
        WHERE t.claim_id = _claim_id
            AND t.status = 'claimed'
            AND t.stage = 1
            AND t.upload_id IS NOT NULL;

        IF FOUND THEN
            UPDATE media.upload up
            SET status = 'refused',
                reason = 'unreadable',
                modified = NOW()
            WHERE up.id = _upload_id;

            RETURN 'refused';
        END IF;
    END IF;

    UPDATE media.processing_task t
    SET status = CASE WHEN t.attempts >= _max_attempts THEN 'failed' ELSE 'waiting' END,
        available_at = NOW() + INTERVAL '1 minute' * t.attempts * t.attempts,
        error = LEFT(_error, 2000),
        finished = CASE WHEN t.attempts >= _max_attempts THEN NOW() END
    WHERE t.claim_id = _claim_id
        AND t.status = 'claimed'
    RETURNING t.status INTO _status;

    RETURN _status;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.fail_processing_task
    TO maw_media;
