-- whether one user may change another: their groups, roles, sign-ins, and whether they are
-- disabled.
--
-- it takes user:manage, and more than the other has.  otherwise somebody trusted only to
-- let people in could disable an admin, or attach a second account of their own to one and
-- become them.  so:
--
--   the primary admin   nobody, other admins included
--   an admin            admins only, whether the other is one by role or is merely in the
--                       group that sees everything
--   anybody else        somebody holding every permission they do
--
-- what the other holds is read from the rows, not media.get_user_permissions: that is empty
-- for a disabled user, and would let anybody re-enable an admin.
--
-- nobody may change their *own* access either, but the callers refuse that themselves, with
-- a different answer.
--
-- the status every function that manages access returns, as MawMedia.Services.Abstractions.
-- AccessOutcome has them:
--
--    0  done
--    1  the caller may not do this at all
--    2  there is no such user, sign-in, group or role
--    3  nobody may change their own access
--    4  this user, group or role is protected from the caller
--    5  one of the groups does not exist, or is not a site group
--    6  one of the roles does not exist
--    7  one of the permissions does not exist
--    8  it would give something the caller does not have themselves
--    9  the name is taken
--   10  it is still in use
--   11  another user has this email
--   12  the user is disabled
--   13  the admin group follows the admin role, and is not set by itself
--   14  the link or code is unknown, used, or too old
--   15  the sign-in already belongs to a user, or was turned away
--   16  it is the only way they can sign in
--   17  the sign-in used has not been confirmed by the user - see media.external_identity
--   18  the invitation is for another email address
--   19  too many invitations are waiting
--   20  the photo was declined for this category before
--   21  too many photos are waiting to be approved
--   22  the end date has passed already
--   23  they joined by this link before, and were removed
--   24  the photo is in another category, or waiting for one
--   25  it is more than they may upload
--   26  the category has a copy of the photo already
--   27  the user may not have a category
CREATE OR REPLACE FUNCTION media.can_manage_user
(
    _user_id UUID,
    _target_user_id UUID
)
RETURNS BOOLEAN
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RETURN FALSE;
    END IF;

    IF EXISTS (SELECT 1 FROM media.user u WHERE u.id = _target_user_id AND u.is_primary_admin) THEN
        RETURN FALSE;
    END IF;

    IF media.get_is_admin(_user_id) THEN
        RETURN TRUE;
    END IF;

    RETURN
        NOT EXISTS
        (
            SELECT 1
            FROM media.user_role ur
            INNER JOIN media.role r
                ON r.id = ur.role_id
            WHERE ur.user_id = _target_user_id
                AND r.is_system
        )
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.user_group ug
            WHERE ug.user_id = _target_user_id
                AND ug.group_id = media.get_admin_group_id()
        )
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.user_role ur
            INNER JOIN media.role_permission rp
                ON rp.role_id = ur.role_id
            WHERE ur.user_id = _target_user_id
                AND rp.permission_code <> ALL(media.get_user_permissions(_user_id))
        );
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.can_manage_user
    TO maw_media;
