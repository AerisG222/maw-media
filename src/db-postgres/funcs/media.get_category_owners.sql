-- who an admin may give a category to: whoever could have made it themselves.  nobody, for a caller who
-- is no admin.  see media.set_category_owner, which goes by the same permission
CREATE OR REPLACE FUNCTION media.get_category_owners
(
    _user_id UUID
)
RETURNS TABLE
(
    id UUID,
    name TEXT
)
AS $$
BEGIN
    IF NOT media.get_is_admin(_user_id) THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        u.id,
        u.name
    FROM media.user u
    WHERE u.disabled_at IS NULL
        AND media.has_permission(u.id, 'category:create')
    ORDER BY
        LOWER(u.name),
        u.id;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_category_owners
    TO maw_media;
