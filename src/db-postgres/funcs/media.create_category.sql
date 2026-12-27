-- makes a category with nothing in it.
--
--   0  done
--   1  the caller may not
--
-- it belongs to whoever makes it, and is a draft: shared with them and the admins until they
-- share it (docs/content-management.md, section 4.2).  that takes category:create.
--
-- an admin can make one in the library instead, which belongs to nobody.  as the admin
-- group is all that can then see it, there has to be one.
--
-- _category_id is the caller's to make, as other ids are.  the slug comes from the name.
CREATE OR REPLACE FUNCTION media.create_category
(
    _user_id UUID,
    _category_id UUID,
    _name TEXT,
    _effective_date DATE,
    _in_library BOOLEAN = FALSE
)
RETURNS INTEGER
AS $$
DECLARE
    _group_ids UUID[] = ARRAY_REMOVE(ARRAY[media.get_admin_group_id()], NULL);
BEGIN
    IF NOT media.has_permission(_user_id, 'category:create') THEN
        RAISE NOTICE 'user % may not create categories', _user_id;
        RETURN 1;
    END IF;

    IF _in_library THEN
        IF NOT media.get_is_admin(_user_id) THEN
            RAISE NOTICE 'user % may not add a category to the library', _user_id;
            RETURN 1;
        END IF;

        IF _group_ids = ARRAY[]::UUID[] THEN
            RAISE EXCEPTION 'there is no admin group to share category % with', _category_id;
        END IF;
    ELSE
        _group_ids := _group_ids || media.ensure_personal_group(_user_id);
    END IF;

    INSERT INTO media.category
    (
        id,
        name,
        slug,
        effective_date,
        created,
        created_by,
        modified,
        modified_by,
        owner_id
    )
    VALUES
    (
        _category_id,
        TRIM(_name),
        -- the rules for a place's slug suit any name
        media.find_category_slug(_category_id, media.build_place_slug(TRIM(_name), _category_id), _effective_date),
        _effective_date,
        NOW(),
        _user_id,
        NOW(),
        _user_id,
        CASE WHEN _in_library THEN NULL ELSE _user_id END
    );

    INSERT INTO media.category_group (category_id, group_id, created, created_by)
    SELECT _category_id, g.id, NOW(), _user_id
    FROM UNNEST(_group_ids) AS g(id);

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'category.create',
        'category',
        _category_id,
        JSONB_BUILD_OBJECT('name', TRIM(_name), 'date', _effective_date, 'inLibrary', _in_library)
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.create_category
    TO maw_media;
