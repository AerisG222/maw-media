-- takes back a request to share a category with a site group, while nobody has decided it.
--
-- returns 0, or 2 when the caller has none waiting
CREATE OR REPLACE FUNCTION media.cancel_share_request
(
    _user_id UUID,
    _category_id UUID,
    _group_id UUID
)
RETURNS INTEGER
AS $$
BEGIN
    DELETE FROM media.share_request sr
    WHERE sr.category_id = _category_id
        AND sr.group_id = _group_id
        AND sr.requested_by = _user_id
        AND sr.decided_at IS NULL
        AND media.can_change_category(_user_id, _category_id, 'category:share');

    IF NOT FOUND THEN
        RAISE NOTICE 'user % is not waiting to share category % with group %', _user_id, _category_id, _group_id;
        RETURN 2;
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES (_user_id, 'category.cancel_share', 'category', _category_id, JSONB_BUILD_OBJECT('group', media.describe_groups(ARRAY[_group_id])->0));

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.cancel_share_request
    TO maw_media;
