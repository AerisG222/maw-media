CREATE TABLE IF NOT EXISTS media.category_group (
    category_id UUID NOT NULL,
    group_id UUID NOT NULL,
    created TIMESTAMPTZ NOT NULL,
    created_by UUID NOT NULL,

    CONSTRAINT pk_media_category_group
    PRIMARY KEY (category_id, group_id),

    CONSTRAINT fk_media_category_group$media_media
    FOREIGN KEY (category_id)
    REFERENCES media.category(id),

    CONSTRAINT fk_media_category_group$media_group
    FOREIGN KEY (group_id)
    REFERENCES media.group(id),

    CONSTRAINT fk_media_category_group$media_user
    FOREIGN KEY (created_by)
    REFERENCES media.user(id)
);

-- 2026-12-27 - begin - let a group add photos
--
-- whether the people in the group may add photos to the category, which whoever owns it then
-- approves (docs/content-management.md, section 4.10).  means nothing for the library's
-- categories, where category:contribute decides.
ALTER TABLE media.category_group
ADD COLUMN IF NOT EXISTS can_contribute BOOLEAN NOT NULL DEFAULT FALSE;
-- 2026-12-27 - end - let a group add photos

GRANT SELECT, INSERT, DELETE
ON media.category_group
TO maw_media;

GRANT UPDATE (can_contribute)
ON media.category_group
TO maw_media;
