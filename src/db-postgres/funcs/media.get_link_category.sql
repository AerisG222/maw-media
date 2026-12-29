-- the category a view only link shows.  its name and date are all there is to know about it:
-- not who owns it, nor who else can see it.
--
-- apart from media.get_link_media, as it may have no photos.  no rows once the link has stopped
-- working
CREATE OR REPLACE FUNCTION media.get_link_category
(
    _link_id UUID
)
RETURNS TABLE
(
    name TEXT,
    effective_date DATE
)
AS $$
BEGIN
    RETURN QUERY
    SELECT
        c.name,
        c.effective_date
    FROM media.share_link sl
    INNER JOIN media.category c
        ON c.id = sl.category_id
    WHERE sl.id = _link_id
        AND media.get_share_link_state(sl.id) = 'working';
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_link_category
    TO maw_media;
