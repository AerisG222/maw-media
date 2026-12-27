-- somebody asking to share a category of theirs with a group of the site's, which an admin
-- decides.  their own groups and people they know need no asking.
--
-- one for each category and group, the latest: asking again after being turned down starts it
-- over, and media.audit_event keeps what happened before.
--
--   waiting    decided_at is null
--   approved   the grant is made then, in media.category_group.  that is what counts from then
--              on, so this says nothing about whether it is still shared
--   declined   approved is false
--
-- see docs/content-management.md, section 4.4
CREATE TABLE IF NOT EXISTS media.share_request (
    category_id UUID NOT NULL,
    group_id UUID NOT NULL,
    requested_by UUID NOT NULL,
    created TIMESTAMPTZ NOT NULL,
    decided_at TIMESTAMPTZ,
    decided_by UUID,
    approved BOOLEAN,

    CONSTRAINT pk_media_share_request
    PRIMARY KEY (category_id, group_id),

    CONSTRAINT ck_media_share_request$decided
    CHECK ((decided_at IS NULL) = (approved IS NULL) AND (decided_at IS NULL) = (decided_by IS NULL)),

    CONSTRAINT fk_media_share_request$media_category
    FOREIGN KEY (category_id)
    REFERENCES media.category(id),

    CONSTRAINT fk_media_share_request$media_group
    FOREIGN KEY (group_id)
    REFERENCES media.group(id),

    CONSTRAINT fk_media_share_request$media_user$requested_by
    FOREIGN KEY (requested_by)
    REFERENCES media.user(id),

    CONSTRAINT fk_media_share_request$media_user$decided_by
    FOREIGN KEY (decided_by)
    REFERENCES media.user(id)
);

GRANT SELECT, INSERT, UPDATE, DELETE
ON media.share_request
TO maw_media;
