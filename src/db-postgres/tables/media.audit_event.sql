-- who changed who may see or do what.
--
-- written by the functions making each change, in the same transaction - there are no
-- triggers here - and only when something really changed.  names are copied into detail
-- because the group or role may since have been renamed.
--
--   action                 subject   detail
--   category.set_groups    category  {"from": [groups], "to": [groups]}
--   media.set_groups       media     the same; "to" is empty when unrestricted
--   user.match_sign_in     user      {"externalId": ..., "email": ...}
--
-- where a group is {"id": ..., "name": ...} - see media.describe_groups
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

-- added to and read, never changed: not even the api can rewrite what happened
GRANT SELECT, INSERT
ON media.audit_event
TO maw_media;
