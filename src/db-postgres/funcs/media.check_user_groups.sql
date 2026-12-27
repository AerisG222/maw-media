-- whether a user may be given these site groups, and no others.  apart from
-- media.set_user_groups so media.approve_sign_in can ask before there is a user: then
-- _target_user_id is null, and they are in none.
--
-- returns a status; the meanings are in media.can_manage_user
CREATE OR REPLACE FUNCTION media.check_user_groups
(
    _target_user_id UUID,
    _group_ids UUID[]
)
RETURNS INTEGER
AS $$
DECLARE
    _admin_group_id UUID = media.get_admin_group_id();
BEGIN
    IF EXISTS
    (
        SELECT 1
        FROM UNNEST(_group_ids) AS requested(id)
        LEFT OUTER JOIN media.group g
            ON g.id = requested.id
            AND g.owner_id IS NULL
        WHERE g.id IS NULL
    )
    THEN
        RAISE NOTICE 'not all of these are site groups: %', _group_ids;
        RETURN 5;
    END IF;

    -- only a change is refused, so a list read back with it in can be sent again
    IF _admin_group_id IS NOT NULL
        AND (_admin_group_id = ANY(_group_ids)) <> EXISTS
        (
            SELECT 1
            FROM media.user_group ug
            WHERE ug.user_id = _target_user_id
                AND ug.group_id = _admin_group_id
        )
    THEN
        RAISE NOTICE 'the admin group is given and taken with the admin role';
        RETURN 13;
    END IF;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.check_user_groups
    TO maw_media;
