-- every claim that is still good, for the api to delete what others left behind
CREATE OR REPLACE FUNCTION media.get_open_processing_claims()
RETURNS SETOF UUID
AS $$
    SELECT t.claim_id
    FROM media.processing_task t
    WHERE t.status = 'claimed';
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_open_processing_claims
    TO maw_media;
