-- what lets a new sign-in be added to a user who already exists.  whoever uses one becomes
-- that user, which is why this is not a kind of invitation: those make somebody new.
--
--   link  made by somebody who may manage the user, and sent to them.  for a user set up
--         ahead of time, or one who can no longer sign in
--   code  made by the user, having just signed in again, to add another way in themselves.
--         it stays in their browser.  the two are told apart so that a code can not be
--         sent to somebody else as if it were a link, which would put them, and whatever
--         they upload, in the sender's account
--
-- only a hash is kept, so reading this table is not enough to use one.
--
-- see docs/content-management.md, section 3.10
CREATE TABLE IF NOT EXISTS media.sign_in_token (
    id UUID NOT NULL,
    kind TEXT NOT NULL,
    token_hash BYTEA NOT NULL,
    user_id UUID NOT NULL,
    created TIMESTAMPTZ NOT NULL,
    created_by UUID NOT NULL,
    expires TIMESTAMPTZ NOT NULL,
    used_at TIMESTAMPTZ,

    CONSTRAINT pk_media_sign_in_token
    PRIMARY KEY (id),

    CONSTRAINT uq_media_sign_in_token$token_hash
    UNIQUE (token_hash),

    CONSTRAINT ck_media_sign_in_token$kind
    CHECK (kind IN ('link', 'code')),

    CONSTRAINT fk_media_sign_in_token$media_user$user_id
    FOREIGN KEY (user_id)
    REFERENCES media.user(id),

    CONSTRAINT fk_media_sign_in_token$media_user$created_by
    FOREIGN KEY (created_by)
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
            AND tablename = 'sign_in_token'
            AND indexname = 'ix_media_sign_in_token$user_id'
    )
    THEN

        CREATE INDEX ix_media_sign_in_token$user_id
        ON media.sign_in_token(user_id);

    END IF;
END
$$;

GRANT SELECT, INSERT, UPDATE
ON media.sign_in_token
TO maw_media;
