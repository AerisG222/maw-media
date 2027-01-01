-- work that was given up on is to be tried again, as often as if it were new: whatever was wrong has
-- been put right, or an admin hopes so.  all of it where _task_ids is null.  those among them that
-- have not failed are left alone.
--
--   0  done
--   1  the caller is not an admin
CREATE OR REPLACE FUNCTION media.retry_processing_tasks
(
    _user_id UUID,
    _task_ids UUID[] = NULL
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.get_is_admin(_user_id) THEN
        RAISE NOTICE 'not authorized - user % is not an admin!', _user_id;
        RETURN 1;
    END IF;

    -- the error stays, for whoever looks while it waits
    UPDATE media.processing_task t
    SET status = 'waiting',
        attempts = 0,
        available_at = NOW(),
        finished = NULL
    WHERE t.status = 'failed'
        AND (_task_ids IS NULL OR t.id = ANY(_task_ids));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.retry_processing_tasks
    TO maw_media;
