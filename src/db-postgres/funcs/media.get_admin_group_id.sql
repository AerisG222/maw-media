-- the group everything is shown to.  owner_id IS NULL matters: anybody may one day call a
-- group of their own "admin".
--
-- being in it goes with the admin role, and media.set_user_roles keeps the two together.
-- null if there is none.
CREATE OR REPLACE FUNCTION media.get_admin_group_id()
RETURNS UUID
AS $$
BEGIN
    RETURN (SELECT g.id FROM media.group g WHERE g.name = 'admin' AND g.owner_id IS NULL);
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_admin_group_id
    TO maw_media;
