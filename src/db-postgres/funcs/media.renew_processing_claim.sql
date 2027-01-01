-- keeps a task for longer.  false when it is no longer theirs, and they can stop.
--
-- it also counts as having been seen (media.processor), or one at a long video would look switched off.
--
-- also after the claim ran out, as long as nobody else has it: the work is as good as before.
CREATE OR REPLACE FUNCTION media.renew_processing_claim
(
    _claim_id UUID,
    _lease INTERVAL
)
RETURNS BOOLEAN
AS $$
DECLARE
    _claimed_by TEXT;
BEGIN
    UPDATE media.processing_task t
    SET available_at = NOW() + _lease
    WHERE t.claim_id = _claim_id
        AND t.status = 'claimed'
    RETURNING t.claimed_by INTO _claimed_by;

    IF NOT FOUND THEN
        RETURN FALSE;
    END IF;

    UPDATE media.processor p
    SET last_seen = NOW()
    WHERE p.name = _claimed_by;

    RETURN TRUE;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.renew_processing_claim
    TO maw_media;
