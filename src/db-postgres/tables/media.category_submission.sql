-- photos added to a category that are not in it yet: whoever runs the category has to approve
-- them first.  approving one moves it to media.category_media.
--
-- kept apart rather than as a flag on media.category_media, which 19 functions and views read.
-- each would have to remember to look at it, and one that forgot would show an unapproved photo
-- to everybody.  this way forgetting shows too little.
--
--   waiting    declined_at is null
--   declined   the row stays, so that whoever added it is told, and cannot simply add it again.
--              approving it after all is still possible.  a photo somebody else took out of the
--              category later is one of these as well
--
-- who sees one: media.can_see_unpublished_media.  see docs/content-management.md, section 4.10
CREATE TABLE IF NOT EXISTS media.category_submission (
    category_id UUID NOT NULL,
    media_id UUID NOT NULL,
    submitted_by UUID NOT NULL,
    created TIMESTAMPTZ NOT NULL,
    declined_at TIMESTAMPTZ,
    declined_by UUID,
    reason TEXT,

    CONSTRAINT pk_media_category_submission
    PRIMARY KEY (category_id, media_id),

    CONSTRAINT ck_media_category_submission$declined
    CHECK ((declined_at IS NULL) = (declined_by IS NULL) AND (reason IS NULL OR declined_at IS NOT NULL)),

    CONSTRAINT fk_media_category_submission$media_category
    FOREIGN KEY (category_id)
    REFERENCES media.category(id),

    CONSTRAINT fk_media_category_submission$media_media
    FOREIGN KEY (media_id)
    REFERENCES media.media(id),

    CONSTRAINT fk_media_category_submission$media_user$submitted_by
    FOREIGN KEY (submitted_by)
    REFERENCES media.user(id),

    CONSTRAINT fk_media_category_submission$media_user$declined_by
    FOREIGN KEY (declined_by)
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
            AND tablename = 'category_submission'
            AND indexname = 'ix_media_category_submission$media_id'
    )
    THEN
        -- asked for each file that media.user_media does not answer for
        CREATE INDEX ix_media_category_submission$media_id
        ON media.category_submission(media_id);
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'category_submission'
            AND indexname = 'ix_media_category_submission$submitted_by'
    )
    THEN
        CREATE INDEX ix_media_category_submission$submitted_by
        ON media.category_submission(submitted_by);
    END IF;
END
$$;

-- 2026-12-31 - begin - a photo waits for one category at most
--
-- see tables/media.category_media.sql.  that it does not wait for one while it is in another is
-- up to media.reserve_media.  any number may have declined it
DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'category_submission'
            AND indexname = 'uq_media_category_submission$media_id$waiting'
    )
    THEN

        CREATE UNIQUE INDEX uq_media_category_submission$media_id$waiting
        ON media.category_submission(media_id)
        WHERE declined_at IS NULL;

    END IF;
END
$$;
-- 2026-12-31 - end - a photo waits for one category at most

GRANT SELECT, INSERT, UPDATE, DELETE
ON media.category_submission
TO maw_media;
