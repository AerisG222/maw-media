-- turns down photos that are waiting to go into a category, all of them or none.  they still
-- belong to whoever added them, who is given the reason, if there is one.
--
--   0  done
--   2  the caller does not decide about this category, or one is not waiting
CREATE OR REPLACE FUNCTION media.decline_category_media
(
    _user_id UUID,
    _category_id UUID,
    _media_ids UUID[],
    _reason TEXT = NULL
)
RETURNS INTEGER
AS $$
BEGIN
    PERFORM 1 FROM media.category c WHERE c.id = _category_id FOR NO KEY UPDATE;

    IF NOT media.can_approve_media(_user_id, _category_id)
        OR EXISTS
        (
            SELECT 1
            FROM UNNEST(_media_ids) AS r(id)
            LEFT OUTER JOIN media.category_submission s
                ON s.media_id = r.id
                AND s.category_id = _category_id
                AND s.declined_at IS NULL
            WHERE s.media_id IS NULL
        )
    THEN
        RAISE NOTICE 'not all of these are waiting for user % in category %', _user_id, _category_id;
        RETURN 2;
    END IF;

    UPDATE media.category_submission s
    SET declined_at = NOW(),
        declined_by = _user_id,
        reason = NULLIF(TRIM(_reason), '')
    WHERE s.category_id = _category_id
        AND s.media_id = ANY(_media_ids);

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'category.decline_media',
        'category',
        _category_id,
        JSONB_BUILD_OBJECT('media', _media_ids, 'reason', NULLIF(TRIM(_reason), ''))
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.decline_category_media
    TO maw_media;
