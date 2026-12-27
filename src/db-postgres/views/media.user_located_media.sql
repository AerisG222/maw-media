-- the media a user may see *and* be told the location of: media.user_media, less the
-- categories that hide locations (media.category.hide_locations) - unless the user owns the
-- category, or is an admin.
--
-- the one place that is decided, as media.user_media is for the media themselves.  whatever
-- gives away where a photo was taken goes through this: coordinates, places, landmarks, the
-- metadata of the file, and search.
--
-- a media in two categories is located for whoever sees it through one that does not hide it:
-- each category answers for the people it is shared with.
--
-- the filter is plain column tests on joined rows, and admins is a handful of rows hashed
-- once, for the reasons media.user_media gives: anything else costs every place listing its
-- parallel plan.
CREATE OR REPLACE VIEW media.user_located_media AS
    SELECT
        um.category_id,
        um.media_id,
        um.user_id
    FROM media.user_media um
    INNER JOIN media.category c
        ON c.id = um.category_id
    LEFT OUTER JOIN
    (
        SELECT DISTINCT ur.user_id
        FROM media.user_role ur
        INNER JOIN media.role r
            ON r.id = ur.role_id
        WHERE r.name = 'admin'
    ) admins
        ON admins.user_id = um.user_id
    WHERE NOT c.hide_locations
        OR c.owner_id = um.user_id
        OR admins.user_id IS NOT NULL;

GRANT SELECT
ON media.user_located_media
TO maw_media;
