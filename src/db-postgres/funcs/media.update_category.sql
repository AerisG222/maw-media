-- changes the name and date of a category.
--
--   0  done
--   1  the caller may not change this category, or there is no such category
--
-- who may: media.can_change_category, with category:edit
--
-- the slug follows the name while the category is a draft.  after that it stays, because
-- people have links to it.  the year is part of those links too, so moving a category to
-- another year does break them, and may need another slug if that year has the same one.
--
-- search finds it by the old name until media.refresh_category_search, which the api calls.
CREATE OR REPLACE FUNCTION media.update_category
(
    _user_id UUID,
    _category_id UUID,
    _name TEXT,
    _effective_date DATE
)
RETURNS INTEGER
AS $$
DECLARE
    _before media.category%ROWTYPE;
    _slug TEXT;
BEGIN
    IF NOT media.can_change_category(_user_id, _category_id, 'category:edit') THEN
        RAISE NOTICE 'user % may not change category %', _user_id, _category_id;
        RETURN 1;
    END IF;

    SELECT c.*
    INTO STRICT _before
    FROM media.category c
    WHERE c.id = _category_id
    FOR UPDATE;

    _name := TRIM(_name);

    IF _before.name = _name AND _before.effective_date = _effective_date THEN
        RETURN 0;
    END IF;

    _slug := _before.slug;

    IF _before.name <> _name AND media.get_is_draft(_category_id) THEN
        _slug := media.build_place_slug(_name, _category_id);
    END IF;

    UPDATE media.category c
    SET name = _name,
        slug = media.find_category_slug(_category_id, _slug, _effective_date),
        effective_date = _effective_date,
        modified = NOW(),
        modified_by = _user_id
    WHERE c.id = _category_id;

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    VALUES
    (
        _user_id,
        'category.update',
        'category',
        _category_id,
        JSONB_BUILD_OBJECT
        (
            'from', JSONB_BUILD_OBJECT('name', _before.name, 'date', _before.effective_date),
            'to', JSONB_BUILD_OBJECT('name', _name, 'date', _effective_date)
        )
    );

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.update_category
    TO maw_media;
