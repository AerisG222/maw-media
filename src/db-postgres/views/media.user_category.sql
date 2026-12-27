CREATE OR REPLACE VIEW media.user_category AS
    SELECT DISTINCT
        cg.category_id,
        ug.user_id
    FROM media.category_group cg
    INNER JOIN media.user_group ug
        ON cg.group_id = ug.group_id;

GRANT SELECT
ON media.user_category
TO maw_media;
