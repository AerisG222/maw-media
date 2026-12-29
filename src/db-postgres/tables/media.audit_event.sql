-- who changed who may see or do what.
--
-- written by the functions making each change, in the same transaction - there are no
-- triggers here - and only when something really changed.  names are copied into detail
-- because the group or role may since have been renamed.
--
--   action                 subject   detail
--   category.set_groups    category  {"from": [groups], "to": [groups]}
--   category.create_link   category  {"linkId": ..., "label": ..., "expires": ..., "canJoin": ...}: a view only link
--   category.update_link   category  {"linkId": ..., "from": {"label": ..., "expires": ..., "canJoin": ...}, "to": {the same}}
--   category.revoke_link   category  {"linkId": ..., "label": ...}
--   category.join_link     category  {"userId": ..., "name": ..., "linkId": ..., "label": ...}: by the person themselves
--   user.join_link         user      {"externalId": ..., "email": ..., "linkId": ..., "label": ...}: a new user, by joining
--   media.set_groups       media     the same; "to" is empty when unrestricted
--   user.approve           user      {"externalId": ..., "email": ...}: a new user, for a sign-in that was pending
--   user.attach_sign_in    user      the same: a pending sign-in given to an existing user
--   user.create            user      {"email": ...}: set up before they signed in
--   user.create_sign_in_link   user  {}
--   user.use_sign_in_link  user      as user.approve, with whose link it was: "madeBy"
--   user.add_sign_in       user      the same, by the user themselves
--   user.confirm_sign_in   user      {"externalId": ...}
--   user.remove_sign_in    user      as user.approve
--   user.match_sign_in     user      the same.  no longer done: matched to a user by email
--   sign_in.reject         sign_in   the same, with no subject_id: its id is not a uuid
--   user.disable, .enable  user      {}
--   user.set_groups        user      {"from": [groups], "to": [groups]}
--   user.set_roles         user      {"from": [roles], "to": [roles]}
--   group.create, .delete  group     {"name": ...}
--   group.update           group     {"from": {"name": ...}, "to": {"name": ...}}
--   role.create, .delete   role      {"name": ..., "description": ..., "permissions": [codes]}
--   role.update            role      {"from": {the same}, "to": {the same}}
--
-- where a group or role is {"id": ..., "name": ...} - see media.describe_groups
CREATE TABLE IF NOT EXISTS media.audit_event (
    id UUID NOT NULL DEFAULT uuidv7(),
    created TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    -- who did it
    user_id UUID NOT NULL,
    action TEXT NOT NULL,
    subject_type TEXT NOT NULL,
    -- no foreign key: the record outlives what it is about
    subject_id UUID NOT NULL,
    detail JSONB NOT NULL,

    CONSTRAINT pk_media_audit_event
    PRIMARY KEY (id),

    CONSTRAINT fk_media_audit_event$media_user
    FOREIGN KEY (user_id)
    REFERENCES media.user(id)
);

-- 2026-12-27 - null for a sign-in, which has no uuid
ALTER TABLE media.audit_event
ALTER COLUMN subject_id DROP NOT NULL;

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'audit_event'
            AND indexname = 'ix_media_audit_event$subject_id'
    )
    THEN
        CREATE INDEX ix_media_audit_event$subject_id
        ON media.audit_event(subject_id);
    END IF;
END
$$;

-- added to and read, never changed: not even the api can rewrite what happened
GRANT SELECT, INSERT
ON media.audit_event
TO maw_media;
