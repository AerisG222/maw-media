CREATE TABLE IF NOT EXISTS media.user_group (
    user_id UUID NOT NULL,
    group_id UUID NOT NULL,
    created TIMESTAMPTZ NOT NULL,
    created_by UUID NOT NULL,

    CONSTRAINT pk_media_user_group
    PRIMARY KEY (user_id, group_id),

    CONSTRAINT fk_media_user_group$media_user
    FOREIGN KEY (user_id)
    REFERENCES media.user(id),

    CONSTRAINT fk_media_user_group$media_group
    FOREIGN KEY (group_id)
    REFERENCES media.group(id),

    CONSTRAINT fk_media_user_group$media_user$created_by
    FOREIGN KEY (created_by)
    REFERENCES media.user(id)
);

GRANT SELECT, INSERT, DELETE
ON media.user_group
TO maw_media;
