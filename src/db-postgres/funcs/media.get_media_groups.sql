-- the groups one media is restricted to, for a screen to show the current
-- choice.
--
--   result 0  ok - group_ids holds the restriction, in name order; empty when there
--             is none.  a personal group is not among them, as in
--             media.get_category_groups
--   result 1  the caller does not have category:share
--   result 2  no such media, or none the caller can see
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
    IF NOT media.has_permission(_user_id, 'category:share') THEN
        result := 1;
        RETURN;
    END IF;

    IF CARDINALITY(media.get_changeable_media(_user_id, ARRAY[_media_id], 'category:share')) = 0 THEN
        result := 2;
        RETURN;
    END IF;

    SELECT COALESCE(ARRAY_AGG(g.id ORDER BY g.name, g.id), ARRAY[]::UUID[])
    INTO group_ids
    FROM media.media_group mg
    INNER JOIN media.group g
        ON g.id = mg.group_id
    WHERE mg.media_id = _media_id
        AND g.kind = 'normal';

    result := 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_media_groups
    TO maw_media;
