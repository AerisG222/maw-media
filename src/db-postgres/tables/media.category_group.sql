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

GRANT SELECT, INSERT, DELETE
ON media.category_group
TO maw_media;
