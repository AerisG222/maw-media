-- the groups one media is restricted to, for an admin screen to show the current
-- choice.
--
--   result 0  ok - group_ids holds the restriction, in name order; empty when there
--             is none
--   result 1  the caller is not an admin
--   result 2  no such media
--
-- an empty array means "follows its category", which is the state of every
-- media until somebody restricts one; see tables/media.media_group.sql.
CREATE OR REPLACE FUNCTION media.get_media_groups
(
    _user_id UUID,
    _media_id UUID,
    OUT result INTEGER,
    OUT group_ids UUID[]
)
AS $$
BEGIN
    IF NOT (SELECT * FROM media.get_is_admin(_user_id)) THEN
        result := 1;
        RETURN;
    END IF;

    IF NOT EXISTS (SELECT 1 FROM media.media WHERE id = _media_id) THEN
        result := 2;
        RETURN;
    END IF;

    SELECT COALESCE(ARRAY_AGG(g.id ORDER BY g.name, g.id), ARRAY[]::UUID[])
    INTO group_ids
    FROM media.media_group mg
    INNER JOIN media.group g
        ON g.id = mg.group_id
    WHERE mg.media_id = _media_id;

    result := 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_media_groups
    TO maw_media;
