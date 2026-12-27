-- what happens when somebody adds photos to a category:
--
--   publish   everybody who sees the category sees them at once - see media.can_approve_media
--   submit    they wait for approval.  for a category somebody owns, this takes being in a
--             group its owner lets add photos.  for the library, category:contribute, and
--             being able to see the category
--   null      they may not
CREATE OR REPLACE FUNCTION media.get_add_media_mode
(
    _user_id UUID,
    _category_id UUID
)
RETURNS TEXT
AS $$
BEGIN
    IF media.can_approve_media(_user_id, _category_id) THEN
        RETURN 'publish';
    END IF;

    IF EXISTS
    (
        SELECT 1
        FROM media.category c
        INNER JOIN media.user_category uc
            ON uc.category_id = c.id
        INNER JOIN media.user u
            ON u.id = uc.user_id
        WHERE c.id = _category_id
            AND u.id = _user_id
            AND u.disabled_at IS NULL
            AND
            (
                (c.owner_id IS NULL AND media.has_permission(_user_id, 'category:contribute'))
                OR
                (
                    c.owner_id IS NOT NULL
                    AND EXISTS
                    (
                        SELECT 1
                        FROM media.category_group cg
                        INNER JOIN media.user_group ug
                            ON ug.group_id = cg.group_id
                        WHERE cg.category_id = c.id
                            AND cg.can_contribute
                            AND ug.user_id = u.id
                    )
                )
            )
    )
    THEN
        RETURN 'submit';
    END IF;

    RETURN NULL;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_add_media_mode
    TO maw_media;
