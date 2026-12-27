-- what a role can be made of.  no rows for a caller who may not manage users
CREATE OR REPLACE FUNCTION media.get_permissions
(
    _user_id UUID
)
RETURNS TABLE
(
    code TEXT,
    label TEXT,
    description TEXT
)
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        p.code,
        p.label,
        p.description
    FROM media.permission p
    ORDER BY p.sort_order;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_permissions
    TO maw_media;
