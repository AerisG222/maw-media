-- uploaded files that are to have a second copy, outside the server, and have none yet.  the one place
-- that decides which: the job that makes them, and what admins see of it, both go by this.  see
-- docs/content-management.md, section 5.3
--
-- only what has been published: it is in a category, so was approved if it had to be, and that category is
-- no draft.  what somebody uploads and never shows to anybody is not worth keeping twice.
--
-- a category of the library that only admins see is meant to be that way, rather than being a draft, so
-- what is in one counts.  media.get_is_draft can not tell the two apart.
--
-- since is when it became so: when it was put there, or when the category was first shared with any of
-- those it is shared with now, or by a link that works now, whichever is later.
CREATE OR REPLACE VIEW media.upload_to_archive
AS
SELECT
    up.id,
    up.user_id,
    up.media_id,
    cm.category_id,
    up.file_name,
    up.file_size,
    up.file_modified,
    up.sha256,
    up.created,
    m.archive_error,
    GREATEST(
        cm.created,
        (
            SELECT MIN(shared.created)
            FROM
            (
                SELECT cg.created
                FROM media.category_group cg
                INNER JOIN media.group g
                    ON g.id = cg.group_id
                WHERE cg.category_id = cm.category_id
                    AND g.id IS DISTINCT FROM media.get_admin_group_id()
                    AND NOT (g.kind = 'personal' AND g.owner_id IS NOT DISTINCT FROM c.owner_id)
                UNION ALL
                SELECT sl.created
                FROM media.share_link sl
                WHERE sl.category_id = cm.category_id
                    AND media.get_share_link_state(sl.id) = 'working'
            ) shared
        )
    ) AS since
FROM media.upload up
INNER JOIN media.media m
    ON m.id = up.media_id
INNER JOIN media.category_media cm
    ON cm.media_id = m.id
INNER JOIN media.category c
    ON c.id = cm.category_id
WHERE up.status = 'received'
    AND m.archived IS NULL
    AND
    (
        c.owner_id IS NULL
        OR NOT media.get_is_draft(c.id)
    );

GRANT SELECT
ON media.upload_to_archive
TO maw_media;
