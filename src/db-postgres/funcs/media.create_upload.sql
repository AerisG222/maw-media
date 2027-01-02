-- makes room for a file somebody is about to send to a category.
--
--   0  done
--   1  the caller may not add to this category, or not upload at all
--   2  no such category
--  21  it would wait for approval, and they have too many that do: media.get_approval_room
--  25  it would be more than they may upload in all
--
-- what the file is called and how large it may be is checked by the api, which has the settings.
--
-- the numbers are among those in media.can_manage_user.
CREATE OR REPLACE FUNCTION media.create_upload
(
    _user_id UUID,
    _upload_id UUID,
    _category_id UUID,
    _file_name TEXT,
    _file_size BIGINT,
    _file_modified TIMESTAMPTZ,
    _default_allowance_bytes BIGINT
)
RETURNS INTEGER
AS $$
DECLARE
    _mode TEXT;
BEGIN
    -- so that files made room for at once are all counted
    PERFORM 1 FROM media.user u WHERE u.id = _user_id FOR NO KEY UPDATE;

    _mode := media.get_add_media_mode(_user_id, _category_id);

    IF _mode IS NULL THEN
        RAISE NOTICE 'user % may not upload to category %', _user_id, _category_id;

        RETURN CASE
            WHEN EXISTS (SELECT 1 FROM media.user_category uc WHERE uc.category_id = _category_id AND uc.user_id = _user_id) THEN 1
            ELSE 2
        END;
    END IF;

    IF _mode = 'submit' AND media.get_approval_room(_user_id) < 1 THEN
        RAISE NOTICE 'user % has too many photos waiting', _user_id;
        RETURN 21;
    END IF;

    -- for now.  until what is uploaded is archived in production there is one copy of it, which is nothing
    -- to ask of anybody else (docs/content-management.md, the order within phase 6).  taking this
    -- out is what opens uploading to everybody who may add photos
    IF NOT media.get_is_admin(_user_id) THEN
        RAISE NOTICE 'only admins can upload so far, and user % is not one', _user_id;
        RETURN 1;
    END IF;

    IF EXISTS
    (
        SELECT 1
        FROM media.get_upload_allowance(_user_id, _default_allowance_bytes) a
        WHERE a.used_bytes + _file_size > a.allowed_bytes
    )
    THEN
        RAISE NOTICE 'user % has no room left for % bytes', _user_id, _file_size;
        RETURN 25;
    END IF;

    INSERT INTO media.upload (id, user_id, category_id, file_name, file_size, file_modified, created, modified)
    VALUES (_upload_id, _user_id, _category_id, _file_name, _file_size, _file_modified, NOW(), NOW());

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.create_upload
    TO maw_media;
