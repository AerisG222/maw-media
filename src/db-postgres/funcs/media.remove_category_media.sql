-- takes photos out of a category, all of them or none.  the photos themselves are kept.
--
-- whoever a photo belongs to may, approved or not, and even once they no longer see the category.
-- so may whoever added one that is still waiting.  whoever runs the category may take out any that
-- is in it; one that is only waiting they decline instead.
--
--   0  done
--   2  one is not there, or not for the caller to take out
--  10  one belongs to the library and is in no other category, so nobody would find it again
--
-- somebody else's photo is left as declined, so that they are told, and it is not simply added
-- again.  a declined one stays for the same reason.
CREATE OR REPLACE FUNCTION media.remove_category_media
(
    _user_id UUID,
    _category_id UUID,
    _media_ids UUID[]
)
RETURNS INTEGER
AS $$
DECLARE
    _runs_it BOOLEAN;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM media.user u WHERE u.id = _user_id AND u.disabled_at IS NULL) THEN
        RAISE NOTICE 'user % is disabled, or does not exist', _user_id;
        RETURN 2;
    END IF;

    PERFORM 1 FROM media.category c WHERE c.id = _category_id FOR NO KEY UPDATE;

    -- so that the last two categories a photo is in cannot both let go of it at once
    PERFORM 1 FROM media.media m WHERE m.id = ANY(_media_ids) ORDER BY m.id FOR NO KEY UPDATE;

    _runs_it := media.can_approve_media(_user_id, _category_id);

    IF EXISTS
    (
        SELECT 1
        FROM UNNEST(_media_ids) AS r(id)
        LEFT OUTER JOIN media.media m
            ON m.id = r.id
        LEFT OUTER JOIN media.category_media cm
            ON cm.media_id = r.id
            AND cm.category_id = _category_id
        LEFT OUTER JOIN media.category_submission s
            ON s.media_id = r.id
            AND s.category_id = _category_id
            AND s.declined_at IS NULL
        WHERE (cm.media_id IS NOT NULL AND (_runs_it OR m.owner_id = _user_id)) IS NOT TRUE
            AND (s.media_id IS NOT NULL AND (s.submitted_by = _user_id OR m.owner_id = _user_id)) IS NOT TRUE
    )
    THEN
        RAISE NOTICE 'not all of these are for user % to take out of category %', _user_id, _category_id;
        RETURN 2;
    END IF;

    IF EXISTS
    (
        SELECT 1
        FROM media.category_media cm
        INNER JOIN media.media m
            ON m.id = cm.media_id
        WHERE cm.category_id = _category_id
            AND cm.media_id = ANY(_media_ids)
            AND m.owner_id IS NULL
            AND NOT EXISTS
            (
                SELECT 1
                FROM media.category_media other
                WHERE other.media_id = cm.media_id
                    AND other.category_id <> _category_id
            )
    )
    THEN
        RAISE NOTICE 'a photo in category % is in no other', _category_id;
        RETURN 10;
    END IF;

    DELETE FROM media.category_submission s
    WHERE s.category_id = _category_id
        AND s.media_id = ANY(_media_ids);

    WITH removed AS
    (
        DELETE FROM media.category_media cm
        WHERE cm.category_id = _category_id
            AND cm.media_id = ANY(_media_ids)
        RETURNING cm.media_id
    )
    INSERT INTO media.category_submission (category_id, media_id, submitted_by, created, declined_at, declined_by)
    SELECT _category_id, m.id, m.owner_id, NOW(), NOW(), _user_id
    FROM removed r
    INNER JOIN media.media m
        ON m.id = r.media_id
    WHERE m.owner_id <> _user_id;

    -- a restriction narrows a category, so there is nothing left for it to narrow.  one that is
    -- still in another category keeps its own: hiding too much is the safer mistake
    DELETE FROM media.media_group mg
    WHERE mg.media_id = ANY(_media_ids)
        AND NOT EXISTS (SELECT 1 FROM media.category_media cm WHERE cm.media_id = mg.media_id);

    PERFORM media.ensure_category_teaser(_user_id, _category_id);

    UPDATE media.category c
    SET modified = NOW(),
        modified_by = _user_id
    WHERE c.id = _category_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'category.remove_media', 'category', _category_id, JSONB_BUILD_OBJECT('media', _media_ids));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.remove_category_media
    TO maw_media;
