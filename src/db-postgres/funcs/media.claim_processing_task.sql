-- hands the next task to a program that can do these stages.  false when there is none for it.
--
-- in this order:
--
--   the earliest stage, so that everybody's thumbnails come before anybody's large sizes
--   whoever was last given one the longest ago, so that somebody adding 2,000 photos does not
--     hold up somebody adding three
--   the oldest
--
-- one whose claim ran out is handed out again, as whoever had it was switched off.  after
-- _max_attempts it is given up on instead, or a file that crashes them would go around for ever.
CREATE OR REPLACE FUNCTION media.claim_processing_task
(
    _claim_id UUID,
    _claimed_by TEXT,
    _stages SMALLINT[],
    _lease INTERVAL,
    _max_attempts INTEGER
)
RETURNS BOOLEAN
AS $$
DECLARE
    _task_id UUID;
BEGIN
    UPDATE media.processing_task t
    SET status = 'failed',
        error = 'never finished',
        finished = NOW()
    WHERE t.id IN
    (
        SELECT e.id
        FROM media.processing_task e
        WHERE e.status = 'claimed'
            AND e.available_at <= NOW()
            AND e.attempts >= _max_attempts
        FOR UPDATE SKIP LOCKED
    );

    -- skip locked, so that two asking at once get two tasks rather than one waiting for the other
    SELECT t.id INTO _task_id
    FROM media.processing_task t
    LEFT OUTER JOIN LATERAL
    (
        SELECT MAX(o.claimed_at) AS claimed_at
        FROM media.processing_task o
        WHERE o.user_id = t.user_id
    ) turn ON TRUE
    WHERE t.status IN ('waiting', 'claimed')
        AND t.available_at <= NOW()
        AND t.stage = ANY(_stages)
    ORDER BY
        t.stage,
        turn.claimed_at NULLS FIRST,
        t.created,
        t.id
    LIMIT 1
    FOR UPDATE OF t SKIP LOCKED;

    IF _task_id IS NULL THEN
        RETURN FALSE;
    END IF;

    UPDATE media.processing_task t
    SET status = 'claimed',
        claim_id = _claim_id,
        claimed_at = CLOCK_TIMESTAMP(),
        claimed_by = _claimed_by,
        available_at = NOW() + _lease,
        attempts = t.attempts + 1
    WHERE t.id = _task_id;

    RETURN TRUE;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.claim_processing_task
    TO maw_media;
