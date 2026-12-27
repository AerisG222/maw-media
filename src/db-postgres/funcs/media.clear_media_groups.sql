-- removes the restriction from one or more media, so each follows its category
-- again.
--
--   0  done
--   1  the caller neither has category:share nor owns any of these
--
-- nothing can block this.  every guard media.set_media_groups applies exists to
-- stop a restricted media leaking through a wider audience, and lifting a
-- restriction only ever widens who may see a media to what its category already
-- allows.  ids naming no media, or media with no restriction, are skipped rather
-- than refused, matching media.bulk_clear_media_gps_override - and so is one the caller
-- cannot see, unless they are an admin.
CREATE OR REPLACE FUNCTION media.clear_media_groups
(
    _user_id UUID,
    _media_ids UUID[]
)
RETURNS INTEGER
AS $$
BEGIN
    _media_ids := media.get_changeable_media(_user_id, _media_ids, 'category:share');

    IF NOT media.has_permission(_user_id, 'category:share') AND CARDINALITY(_media_ids) = 0 THEN
        RETURN 1;
    END IF;

    -- before the change, while what it replaces can still be read
    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    SELECT
        _user_id,
        'media.set_groups',
        'media',
        change.media_id,
        JSONB_BUILD_OBJECT('from', change.before, 'to', change.after)
    FROM
    (
        SELECT
            m.id AS media_id,
            media.describe_groups(ARRAY_AGG(mg.group_id)) AS before,
            '[]'::JSONB AS after
        FROM (SELECT DISTINCT x.id FROM UNNEST(_media_ids) AS x(id)) m
        LEFT OUTER JOIN media.media_group mg
            ON mg.media_id = m.id
        GROUP BY m.id
    ) change
    WHERE change.before <> change.after;

    DELETE FROM media.media_group mg
    WHERE mg.media_id = ANY(_media_ids);

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.clear_media_groups
    TO maw_media;
