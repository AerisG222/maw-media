-- roles as media.audit_event records them: [{"id": ..., "name": ...}], in name order
CREATE OR REPLACE FUNCTION media.describe_roles
(
    _role_ids UUID[]
)
RETURNS JSONB
AS $$
BEGIN
    RETURN COALESCE
    (
        (
            SELECT JSONB_AGG(JSONB_BUILD_OBJECT('id', r.id, 'name', r.name) ORDER BY r.name, r.id)
            FROM media.role r
            WHERE r.id = ANY(_role_ids)
        ),
        '[]'::JSONB
    );
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.describe_roles
    TO maw_media;
