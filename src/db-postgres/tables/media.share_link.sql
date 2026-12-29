-- a link anyone can open to look at one category, with no account.  what it shows is less than
-- a member of a group sees.
--
-- it belongs to the category and not to whoever made it: it works until it is turned off or
-- reaches its end, whoever has the category by then.  whether it does is
-- media.get_share_link_state's to say.
--
--   token_hash       what a link is found by
--   token_encrypted  the token itself, so that whoever runs the category can copy the link
--                    again when reviewing it.  the api holds the key, so reading this table is
--                    not enough to use one
--   label            to tell several to one category apart: "for the team"
--   expires          null, as most are, for one that works until it is turned off
--   can_join         whether somebody looking may sign in to keep access: media.join_share_link
--   revoked_at       turned off, which is final: one that got loose is not to come back by
--                    mistake
--
-- see docs/content-management.md, section 4.9
CREATE TABLE IF NOT EXISTS media.share_link (
    id UUID NOT NULL,
    category_id UUID NOT NULL,
    token_hash BYTEA NOT NULL,
    token_encrypted BYTEA NOT NULL,
    label TEXT,
    created TIMESTAMPTZ NOT NULL,
    created_by UUID NOT NULL,
    expires TIMESTAMPTZ,
    revoked_at TIMESTAMPTZ,
    last_used TIMESTAMPTZ,

    CONSTRAINT pk_media_share_link
    PRIMARY KEY (id),

    CONSTRAINT uq_media_share_link$token_hash
    UNIQUE (token_hash),

    CONSTRAINT fk_media_share_link$media_category
    FOREIGN KEY (category_id)
    REFERENCES media.category(id),

    CONSTRAINT fk_media_share_link$media_user$created_by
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
            AND tablename = 'share_link'
            AND indexname = 'ix_media_share_link$category_id'
    )
    THEN

        CREATE INDEX ix_media_share_link$category_id
        ON media.share_link(category_id);

    END IF;
END
$$;

-- 2026-12-28 - begin - let people join.  off unless asked for, as access somebody gets this way
-- outlasts the link
ALTER TABLE media.share_link
ADD COLUMN IF NOT EXISTS can_join BOOLEAN NOT NULL DEFAULT FALSE;
-- 2026-12-28 - end - let people join

GRANT SELECT, INSERT, UPDATE
ON media.share_link
TO maw_media;
