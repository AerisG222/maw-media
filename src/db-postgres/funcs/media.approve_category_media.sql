-- puts photos that are waiting into the category, all of them or none.  one that was declined can
-- be approved after all, unless it has gone to another category since.
--
--   0  done
--   2  the caller does not decide about this category, or one is not waiting: somebody else
--      decided, or it was withdrawn
--   4  one cannot be restricted, as it is the cover of a place
--   5  _group_ids is empty, or has a group the category is not shared with
--  10  one is the cover of a place, which this category would hide the location of
--  24  one is in another category, or waiting for one
--  26  this category has a copy of one already
--
-- with _group_ids they are restricted to those groups in the same transaction, so that the rest
-- of those who see the category never do see them.  null leaves them unrestricted; empty is
-- refused, as it could be meant either way.
CREATE OR REPLACE FUNCTION media.approve_category_media
(
    _user_id UUID,
    _category_id UUID,
    _media_ids UUID[],
    _group_ids UUID[] = NULL
)
RETURNS INTEGER
AS $$
DECLARE
    _status INTEGER;
    _is_free BOOLEAN;
BEGIN
    _is_free := media.reserve_uploads(_category_id, _media_ids);

    PERFORM 1 FROM media.category c WHERE c.id = _category_id FOR NO KEY UPDATE;

    IF NOT media.can_approve_media(_user_id, _category_id)
        OR EXISTS
        (
            SELECT 1
            FROM UNNEST(_media_ids) AS r(id)
            LEFT OUTER JOIN media.category_submission s
                ON s.media_id = r.id
                AND s.category_id = _category_id
            WHERE s.media_id IS NULL
        )
    THEN
        RAISE NOTICE 'not all of these are waiting for user % in category %', _user_id, _category_id;
        RETURN 2;
    END IF;

    IF _group_ids IS NOT NULL
        AND
        (
            CARDINALITY(_group_ids) = 0
            OR EXISTS
            (
                SELECT 1
                FROM UNNEST(_group_ids) AS r(id)
                WHERE NOT EXISTS
                (
                    SELECT 1
                    FROM media.category_group cg
                    INNER JOIN media.group g
                        ON g.id = cg.group_id
                    WHERE cg.category_id = _category_id
                        AND g.id = r.id
                        AND g.kind = 'normal'
                )
            )
        )
    THEN
        RAISE NOTICE 'category % is not shared with all of these groups', _category_id;
        RETURN 5;
    END IF;

    IF NOT media.reserve_media(_category_id, _media_ids) THEN
        RAISE NOTICE 'a photo for category % is in another, or waiting for it', _category_id;
        RETURN 24;
    END IF;

    IF NOT _is_free THEN
        RAISE NOTICE 'category % has a copy of one of these', _category_id;
        RETURN 26;
    END IF;

    -- a block of its own, so that all of it is undone if they cannot be restricted
    BEGIN
        _status := media.publish_media(_user_id, _category_id, _media_ids);

        IF _status <> 0 THEN
            RETURN _status;
        END IF;

        IF _group_ids IS NOT NULL
            AND (SELECT COUNT(1) FROM media.set_media_groups(_user_id, _media_ids, _group_ids) r WHERE r.outcome <> 'applied') > 0
        THEN
            RAISE EXCEPTION 'cannot restrict these' USING ERRCODE = 'MW001';
        END IF;
    EXCEPTION
        WHEN SQLSTATE 'MW001' THEN
            RAISE NOTICE 'not all of these can be restricted';
            RETURN 4;
    END;

    PERFORM media.ensure_category_teaser(_user_id, _category_id);

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'category.approve_media', 'category', _category_id, JSONB_BUILD_OBJECT('media', _media_ids));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.approve_category_media
    TO maw_media;
