-- the task somebody claimed, and what is needed to do it.  nothing once it is done, or somebody else
-- has it.
CREATE OR REPLACE FUNCTION media.get_processing_claim
(
    _claim_id UUID
)
RETURNS TABLE
(
    stage SMALLINT,
    available_at TIMESTAMPTZ,
    upload_id UUID,
    uploaded_by UUID,
    file_name TEXT,
    file_size BIGINT,
    file_modified TIMESTAMPTZ,
    media_id UUID,
    media_type TEXT,
    -- of anything made of it so far, as the rest is to be called the same
    media_path TEXT
)
AS $$
    SELECT
        t.stage,
        t.available_at,
        up.id,
        up.user_id,
        up.file_name,
        up.file_size,
        up.file_modified,
        t.media_id,
        ty.code,
        (SELECT MIN(f.path) FROM media.file f WHERE f.media_id = t.media_id)
    FROM media.processing_task t
    LEFT OUTER JOIN media.upload up
        ON up.id = t.upload_id
    LEFT OUTER JOIN media.media m
        ON m.id = t.media_id
    LEFT OUTER JOIN media.type ty
        ON ty.id = m.type_id
    WHERE t.claim_id = _claim_id
        AND t.status = 'claimed';
$$ LANGUAGE sql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_processing_claim
    TO maw_media;
