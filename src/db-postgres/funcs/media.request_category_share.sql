-- asks an admin to let the caller share a category of theirs with a site group.  the rest of
-- the category's sharing is not held up by it.
--
--   0  asked, or already waiting
--   2  no such category, or not the caller's
--   5  not a group that has to be asked about - see media.get_category_sharing
--
-- one that was declined can be asked again.  the numbers are among those in
-- media.can_manage_user.
CREATE OR REPLACE FUNCTION media.request_category_share
(
    _user_id UUID,
    _category_id UUID,
    _group_id UUID
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM media.category c WHERE c.id = _category_id AND c.owner_id = _user_id)
        OR NOT media.can_change_category(_user_id, _category_id, 'category:share')
    THEN
        RAISE NOTICE 'user % has no category %', _user_id, _category_id;
        RETURN 2;
    END IF;

    IF NOT EXISTS
    (
        SELECT 1
        FROM media.get_category_sharing(_user_id, _category_id) s
        WHERE s.id = _group_id
            AND s.needs_review
    )
    THEN
        RAISE NOTICE 'sharing category % with group % is not something to ask for', _category_id, _group_id;
        RETURN 5;
    END IF;

    INSERT INTO media.share_request AS sr (category_id, group_id, requested_by, created)
    VALUES (_category_id, _group_id, _user_id, NOW())
    ON CONFLICT (category_id, group_id) DO UPDATE
    SET requested_by = EXCLUDED.requested_by,
        created = EXCLUDED.created,
        decided_at = NULL,
        decided_by = NULL,
        approved = NULL
    WHERE sr.decided_at IS NOT NULL;

    IF FOUND THEN
        INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
        VALUES (_user_id, 'category.request_share', 'category', _category_id, JSONB_BUILD_OBJECT('group', media.describe_groups(ARRAY[_group_id])->0));
    END IF;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.request_category_share
    TO maw_media;
