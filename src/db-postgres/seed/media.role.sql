-- the roles there are to begin with, and who is an admin to begin with.
--
-- once, into an empty table.  not on every deploy: the members of the admin group are
-- made admins here because until 2026-12-27 being in it is what made them one, and
-- repeating that would give the role back to anybody it was later taken from.
DO
$$
DECLARE
    _admin_id UUID = '019b60c2-5a10-7c4e-9d3b-2f6a81c0e4d7';
    _contributor_id UUID = '019b60c2-5a11-7a83-b5f1-6c09d7e2a358';
BEGIN

    IF NOT EXISTS (SELECT 1 FROM media.role) THEN

        INSERT INTO media.role (id, name, description, is_system, created) VALUES
            (_admin_id,       'admin',       'May do everything',                               TRUE,  NOW()),
            (_contributor_id, 'contributor', 'Creates categories, and shares what is their own', FALSE, NOW());

        INSERT INTO media.role_permission (role_id, permission_code, created)
        VALUES (_contributor_id, 'category:create', NOW());

        INSERT INTO media.user_role (user_id, role_id, created, created_by)
        SELECT
            ug.user_id,
            _admin_id,
            NOW(),
            ug.created_by
        FROM media.user_group ug
        INNER JOIN media.group g
            ON g.id = ug.group_id
        WHERE g.name = 'admin'
            AND g.owner_id IS NULL;

    END IF;

END
$$;
