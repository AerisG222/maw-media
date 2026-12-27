CREATE TABLE IF NOT EXISTS media.role_permission (
    role_id UUID NOT NULL,
    permission_code TEXT NOT NULL,
    created TIMESTAMPTZ NOT NULL,
    -- null for the ones the deploy makes, as in media.role
    created_by UUID,

    CONSTRAINT pk_media_role_permission
    PRIMARY KEY (role_id, permission_code),

    -- CASCADE: what a role allows has nothing to say once the role is gone
    CONSTRAINT fk_media_role_permission$media_role
    FOREIGN KEY (role_id)
    REFERENCES media.role(id)
    ON DELETE CASCADE,

    CONSTRAINT fk_media_role_permission$media_permission
    FOREIGN KEY (permission_code)
    REFERENCES media.permission(code),

    CONSTRAINT fk_media_role_permission$media_user
    FOREIGN KEY (created_by)
    REFERENCES media.user(id)
);

-- only for the functions media.role names
GRANT SELECT, INSERT, DELETE
ON media.role_permission
TO maw_media;
