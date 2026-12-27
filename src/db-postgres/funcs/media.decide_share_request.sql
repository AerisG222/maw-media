-- an admin's answer to somebody asking to share a category with a site group.  approving
-- shares it, there and then.
--
--   0  done
--   1  the caller is not an admin
--   2  nothing is waiting: it was decided, or taken back
CREATE OR REPLACE FUNCTION media.decide_share_request
(
    _user_id UUID,
    _category_id UUID,
    _group_id UUID,
    _approve BOOLEAN
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.get_is_admin(_user_id) THEN
        RAISE NOTICE 'user % is not an admin', _user_id;
        RETURN 1;
    END IF;

    UPDATE media.share_request sr
    SET decided_at = NOW(),
        decided_by = _user_id,
        approved = _approve
    WHERE sr.category_id = _category_id
        AND sr.group_id = _group_id
        AND sr.decided_at IS NULL;

    IF NOT FOUND THEN
        RAISE NOTICE 'nobody is waiting to share category % with group %', _category_id, _group_id;
        RETURN 2;
    END IF;

    IF _approve THEN
        INSERT INTO media.category_group (category_id, group_id, created, created_by)
        VALUES (_category_id, _group_id, NOW(), _user_id)
        ON CONFLICT (category_id, group_id) DO NOTHING;

        -- for the reason media.set_category_groups gives
        UPDATE media.category c
        SET modified = NOW(),
            modified_by = _user_id
        WHERE c.id = _category_id;
    END IF;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        CASE WHEN _approve THEN 'category.approve_share' ELSE 'category.decline_share' END,
        'category',
        _category_id,
        JSONB_BUILD_OBJECT('group', media.describe_groups(ARRAY[_group_id])->0)
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.decide_share_request
    TO maw_media;
