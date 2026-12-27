-- whether somebody decides which photos go into a category: whoever owns it, and admins.  what
-- they add themselves needs no approval.
--
-- not whoever has category:edit, for the library: an admin gave them that to correct what is
-- there, not to decide what others see.
CREATE OR REPLACE FUNCTION media.can_approve_media
(
    _user_id UUID,
    _category_id UUID
)
RETURNS BOOLEAN
AS $$
BEGIN
    RETURN media.can_change_category(_user_id, _category_id, 'category:edit')
        AND
        (
            media.get_is_admin(_user_id)
            OR EXISTS
            (
                SELECT 1
                FROM media.category c
                WHERE c.id = _category_id
                    AND c.owner_id = _user_id
            )
        );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.can_approve_media
    TO maw_media;
