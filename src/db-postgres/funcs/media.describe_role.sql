-- one role as media.audit_event records a change to it
CREATE OR REPLACE FUNCTION media.describe_role
(
    _role_id UUID
)
RETURNS JSONB
AS $$
BEGIN
    RETURN
    (
        SELECT JSONB_BUILD_OBJECT
        (
            'name', r.name,
            'description', r.description,
            'permissions', COALESCE
            (
                (
                    SELECT JSONB_AGG(rp.permission_code ORDER BY rp.permission_code)
                    FROM media.role_permission rp
                    WHERE rp.role_id = r.id
                ),
                '[]'::JSONB
            )
        )
        FROM media.role r
        WHERE r.id = _role_id
    );
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.describe_role
    TO maw_media;
