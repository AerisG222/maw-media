-- who signed in to keep access to what a view only link shows: media.join_share_link.
--
-- it gives no access itself.  that is the category being shared with them by themselves, as
-- media.set_category_person does, and is taken away the same way.  this says which link they
-- came by, for whoever looks after the category to see.
--
-- kept once they no longer have access, so that they cannot come back by the same link.
--
-- see docs/content-management.md, section 4.9
CREATE TABLE IF NOT EXISTS media.share_link_join (
    link_id UUID NOT NULL,
    user_id UUID NOT NULL,
    created TIMESTAMPTZ NOT NULL,

    CONSTRAINT pk_media_share_link_join
    PRIMARY KEY (link_id, user_id),

    CONSTRAINT fk_media_share_link_join$media_share_link
    FOREIGN KEY (link_id)
    REFERENCES media.share_link(id),

    CONSTRAINT fk_media_share_link_join$media_user
    FOREIGN KEY (user_id)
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
            AND tablename = 'share_link_join'
            AND indexname = 'ix_media_share_link_join$user_id'
    )
    THEN

        CREATE INDEX ix_media_share_link_join$user_id
        ON media.share_link_join(user_id);

    END IF;
END
$$;

GRANT SELECT, INSERT
ON media.share_link_join
TO maw_media;
