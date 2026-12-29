-- which media a view only link shows: the second and last visibility rule, next to
-- media.user_media.
--
-- everything opened with a link reads this and never media.user_media, as there is no user to
-- ask about.  what it leaves out:
--
--   a link that is off or has ended shows nothing
--   a restricted media is shown to nobody, whatever groups it is restricted to: nobody can say
--   which of them somebody with a link is in
--   one waiting for approval is not in media.category_media to begin with
--
-- which columns and files may be shown is for media.get_link_category, media.get_link_media and
-- media.get_link_file.  see docs/content-management.md, section 4.9
CREATE OR REPLACE VIEW media.link_media AS
    SELECT
        sl.id AS link_id,
        cm.category_id,
        cm.media_id,
        cm.slug AS media_slug
    FROM media.share_link sl
    INNER JOIN media.category_media cm
        ON cm.category_id = sl.category_id
    WHERE media.get_share_link_state(sl.id) = 'working'
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.media_group mg
            WHERE mg.media_id = cm.media_id
        );

GRANT SELECT
ON media.link_media
TO maw_media;
