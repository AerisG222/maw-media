-- the caller's own photos that are in no category, and not waiting for one either, newest first.
-- one row per file.  without this there would be no finding one again after withdrawing it.
--
-- one that was declined is among them, as it can go to any category but the one that did.
CREATE OR REPLACE FUNCTION media.get_unfiled_media
(
    _user_id UUID,
    _exclude_src_files BOOLEAN = FALSE
)
RETURNS TABLE
(
    media_id UUID,
    media_slug TEXT,
    media_type TEXT,
    file_id UUID,
    file_path TEXT,
    file_type TEXT,
    file_scale TEXT,
    created TIMESTAMPTZ
)
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM media.user u WHERE u.id = _user_id AND u.disabled_at IS NULL) THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        m.id,
        media.build_media_slug(m.id),
        md.media_type,
        md.file_id,
        md.file_path,
        md.file_type,
        md.file_scale,
        m.created
    FROM media.media m
    INNER JOIN media.media_detail md
        ON md.media_id = m.id
        AND (NOT _exclude_src_files OR md.file_scale <> 'src')
    WHERE m.owner_id = _user_id
        AND NOT EXISTS (SELECT 1 FROM media.category_media cm WHERE cm.media_id = m.id)
        AND NOT EXISTS (SELECT 1 FROM media.category_submission s WHERE s.media_id = m.id AND s.declined_at IS NULL)
    ORDER BY
        m.created DESC,
        m.id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_unfiled_media
    TO maw_media;
