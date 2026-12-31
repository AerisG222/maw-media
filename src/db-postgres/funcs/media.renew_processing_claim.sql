-- keeps a task for longer.  false when it is no longer theirs, and they can stop.
--
-- also after the claim ran out, as long as nobody else has it: the work is as good as before.
CREATE OR REPLACE FUNCTION media.renew_processing_claim
(
    _claim_id UUID,
    _lease INTERVAL
)
RETURNS BOOLEAN
AS $$
BEGIN
    UPDATE media.processing_task t
    SET available_at = NOW() + _lease
    WHERE t.claim_id = _claim_id
        AND t.status = 'claimed';

    RETURN FOUND;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.renew_processing_claim
    TO maw_media;
