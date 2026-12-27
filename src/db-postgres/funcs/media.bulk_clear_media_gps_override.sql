-- removes the operator's correction from many media at once, so each falls back
-- to the coordinate its own file recorded.
--
-- the counterpart of media.bulk_set_media_gps_override, and authorized by the same
-- rule, with the same answers.  that keeps "who may undo this" the same question as
-- "who may do this".
--
-- ids naming no media, or media with no override, are skipped rather than
-- refused, matching how the set function treats an id it cannot find.  a bulk
-- correction is a selection from a screen, and failing the whole batch because one
-- item had nothing to undo would make the client retry work that already landed.
--
-- the place tree and the orphaned media.location rows are handled exactly as
-- media.clear_media_gps_override describes: the first needs nothing, and the
-- second is kept on purpose.
CREATE OR REPLACE FUNCTION media.bulk_clear_media_gps_override
(
    _user_id UUID,
    _media_ids UUID[]
)
RETURNS INTEGER
AS $$
DECLARE
    _changeable UUID[];
BEGIN
    _changeable := media.get_changeable_media(_user_id, _media_ids, 'gps:edit');

    IF CARDINALITY(_changeable) = 0
        OR EXISTS
        (
            SELECT 1
            FROM media.user_media um
            WHERE um.user_id = _user_id
                AND um.media_id = ANY(_media_ids)
                AND um.media_id <> ALL(_changeable)
        )
    THEN
        RETURN 1;
    END IF;

    UPDATE media.media
    SET location_override_id = NULL
    WHERE id = ANY(_changeable)
        AND location_override_id IS NOT NULL;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.bulk_clear_media_gps_override
    TO maw_media;
