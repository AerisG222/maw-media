-- a link somebody sends to let a person in, with no admin having to agree.  whoever opens it
-- and signs in gets a user of their own, which is what tells it from media.sign_in_token.
--
-- it works once, and what it lets them see is the group it is for.  without one they are
-- somebody its sender can add to groups later.
--
-- kept once accepted, as that is the record of who invited whom: media.get_people, and
-- media.get_inviters.  whether it can still be used is media.get_open_invitation's to say.
--
--   group_id  null for one without a group, and for one whose group has been deleted
--             (media.close_group_invitations)
--   email     if given, only somebody signing in with that address, verified, can accept it.
--             that narrows who may use the link, and is never enough by itself
--
-- only a hash of the token is kept, so reading this table is not enough to use one.
--
-- see docs/content-management.md, section 4.3
CREATE TABLE IF NOT EXISTS media.invitation (
    id UUID NOT NULL,
    token_hash BYTEA NOT NULL,
    group_id UUID,
    email TEXT,
    created TIMESTAMPTZ NOT NULL,
    created_by UUID NOT NULL,
    expires TIMESTAMPTZ NOT NULL,
    revoked_at TIMESTAMPTZ,
    accepted_at TIMESTAMPTZ,
    accepted_by UUID,

    CONSTRAINT pk_media_invitation
    PRIMARY KEY (id),

    CONSTRAINT uq_media_invitation$token_hash
    UNIQUE (token_hash),

    CONSTRAINT ck_media_invitation$accepted
    CHECK ((accepted_at IS NULL) = (accepted_by IS NULL)),

    CONSTRAINT ck_media_invitation$revoked
    CHECK (revoked_at IS NULL OR accepted_at IS NULL),

    CONSTRAINT fk_media_invitation$media_group
    FOREIGN KEY (group_id)
    REFERENCES media.group(id),

    CONSTRAINT fk_media_invitation$media_user$created_by
    FOREIGN KEY (created_by)
    REFERENCES media.user(id),

    CONSTRAINT fk_media_invitation$media_user$accepted_by
    FOREIGN KEY (accepted_by)
    REFERENCES media.user(id)
);

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'invitation'
            AND indexname = 'ix_media_invitation$created_by'
    )
    THEN

        CREATE INDEX ix_media_invitation$created_by
        ON media.invitation(created_by);

    END IF;
END
$$;

GRANT SELECT, INSERT, UPDATE
ON media.invitation
TO maw_media;
