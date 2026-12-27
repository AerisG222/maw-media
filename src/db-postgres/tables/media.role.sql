-- a set of permissions, for what somebody may *do*: "gps editor", "contributor".
--
-- not to be confused with media.group, which is who may *see* - and which was called
-- media.role until 2026-12-27.  a role grants no visibility and a group no ability;
-- people are put in each directly.  see docs/content-management.md, section 2.
--
-- is_system marks admin, which holds every permission without a row saying so - see
-- media.has_permission - and is not to be renamed, edited or deleted.
CREATE TABLE IF NOT EXISTS media.role (
    id UUID NOT NULL,
    name TEXT NOT NULL,
    description TEXT NOT NULL,
    is_system BOOLEAN NOT NULL DEFAULT FALSE,
    created TIMESTAMPTZ NOT NULL,
    -- null for the ones the deploy makes, which run before there is anybody
    created_by UUID,

    CONSTRAINT pk_media_role
    PRIMARY KEY (id),

    CONSTRAINT fk_media_role$media_user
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
            AND tablename = 'role'
            AND indexname = 'uq_media_role$name'
    )
    THEN
        -- can not create unique constraint w/ an expression
        CREATE UNIQUE INDEX uq_media_role$name
        ON media.role(LOWER(TRIM(name)));
    END IF;
END
$$;

-- 2026-12-27 - written by media.create_role, update_role and delete_role, and those of
-- media.user_role by set_user_roles.  each checks who is asking; nothing else should
-- write to these, as anything that does could make somebody an admin
GRANT SELECT, INSERT, UPDATE, DELETE
ON media.role
TO maw_media;
