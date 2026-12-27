-- sets the groups a category is granted to, replacing the ones it has.
--
-- the first writer of media.category_group this api has had - categories were
-- granted groups outside it until now.
--
-- all or nothing, like media.set_media_groups: everything is checked first, and if
-- anything is wrong nothing changes and every problem is returned.  one row per
-- problem, or a single 'applied' row:
--
--   not_admin            the caller neither owns the category nor has category:share
--                        (alone).  named for what it once meant, and kept as the api
--                        before this one knows it
--   not_found            no such category, or none the caller can see (alone)
--   no_groups            no groups were named (alone).  a category granted to
--                        nobody is hidden from everyone, admins included, with
--                        nothing in the api to find it again.  one that somebody owns can be
--                        left with none, as they keep it: it is a draft again
--   unknown_group        detail is the id of a group that does not exist, or is not
--                        the caller's to choose - see media.get_category_sharing
--   needs_review         detail is the id of a site group that an admin has to agree to
--                        first - see media.request_category_share
--   would_hide_from_you  the caller holds none of the new groups, so the change
--                        would hide the category from whoever is making it.  for
--                        a media there is a listing to recover from that; for a
--                        category there is not
--   restriction_depends  affected_media_id is a restricted media in this
--                        category whose restriction lists detail, a group being
--                        removed.  removing it would leave that restriction
--                        naming a group the category no longer grants - exactly
--                        what media.set_media_groups refuses to create, since such
--                        a group grants nothing.  change the media's restriction
--                        first
--   applied              done
--
-- unless an admin is asking, the admin group stays if the category has it, whatever was
-- asked for, so that nobody hides a category from the admins.
--
-- a personal group on the category always stays, whoever asks.  they are not shown it, so
-- leaving it out cannot mean it should go - and its owner would no longer see what is theirs.
--
-- groups that stay are left untouched, so their created / created_by keep
-- recording when they were first granted.
--
-- the category's modified time is bumped, because clients sync categories
-- incrementally on it (media.get_categories, _modified_after): a user newly
-- granted the category would otherwise never receive it, its timestamp being
-- older than their last sync.  a user who *loses* the category simply stops
-- receiving it, so they are told to start over: media.mark_access_changed.
CREATE OR REPLACE FUNCTION media.set_category_groups
(
    _user_id UUID,
    _category_id UUID,
    _group_ids UUID[]
)
RETURNS TABLE
(
    affected_media_id UUID,
    outcome TEXT,
    detail TEXT
)
AS $$
DECLARE
    _before UUID[];
    _personal UUID[];
    _viewers UUID[];
BEGIN
    IF NOT media.can_change_category(_user_id, _category_id, 'category:share') THEN
        RETURN QUERY
        SELECT
            NULL::UUID,
            CASE WHEN media.has_permission(_user_id, 'category:share') THEN 'not_found' ELSE 'not_admin' END,
            NULL::TEXT;
        RETURN;
    END IF;

    _group_ids := COALESCE(_group_ids, ARRAY[]::UUID[]);

    IF CARDINALITY(_group_ids) = 0
        AND EXISTS (SELECT 1 FROM media.category c WHERE c.id = _category_id AND c.owner_id IS NULL)
    THEN
        RETURN QUERY SELECT NULL::UUID, 'no_groups'::TEXT, NULL::TEXT;
        RETURN;
    END IF;

    -- an admin sees everything, and would have no way to notice that they no longer do.
    -- so nobody else can take the admin group away: it is kept, rather than refused
    -- (docs/content-management.md, section 4.5)
    IF NOT media.get_is_admin(_user_id)
        AND EXISTS
        (
            SELECT 1
            FROM media.category_group cg
            WHERE cg.category_id = _category_id
                AND cg.group_id = media.get_admin_group_id()
        )
    THEN
        _group_ids := _group_ids || media.get_admin_group_id();
    END IF;

    _personal := ARRAY
    (
        SELECT g.id
        FROM media.category_group cg
        INNER JOIN media.group g
            ON g.id = cg.group_id
        WHERE cg.category_id = _category_id
            AND g.kind = 'personal'
    );

    _group_ids := _group_ids || _personal;

    RETURN QUERY
    WITH requested_groups AS
    (
        -- name is null when there is no such group: a real one always has a name
        SELECT DISTINCT r.id, g.name, g.needs_review
        FROM UNNEST(_group_ids) AS r(id)
        LEFT OUTER JOIN
        (
            SELECT s.id, s.name, s.needs_review
            FROM media.get_category_sharing(_user_id, _category_id) s

            UNION ALL

            SELECT pg.id, pg.name, FALSE
            FROM media.group pg
            WHERE pg.id = ANY(_personal)
        ) g
            ON g.id = r.id
    ),
    removed_groups AS
    (
        SELECT cg.group_id, g.name
        FROM media.category_group cg
        INNER JOIN media.group g
            ON g.id = cg.group_id
        WHERE cg.category_id = _category_id
            AND cg.group_id NOT IN
            (
                SELECT rr.id
                FROM requested_groups rr
                WHERE rr.name IS NOT NULL
            )
    )
    SELECT NULL::UUID, 'unknown_group'::TEXT, rr.id::TEXT
    FROM requested_groups rr
    WHERE rr.name IS NULL

    UNION ALL

    SELECT NULL::UUID, 'needs_review'::TEXT, rr.id::TEXT
    FROM requested_groups rr
    WHERE rr.needs_review

    UNION ALL

    -- only judged once every group is known: with an unknown one in the list, the
    -- answer would be about a list that cannot be applied anyway
    SELECT NULL::UUID, 'would_hide_from_you'::TEXT, NULL::TEXT
    WHERE NOT EXISTS (SELECT 1 FROM requested_groups rr WHERE rr.name IS NULL)
        AND NOT EXISTS
        (
            SELECT 1
            FROM requested_groups rr
            INNER JOIN media.user_group ug
                ON ug.group_id = rr.id
            WHERE ug.user_id = _user_id
        )

    UNION ALL

    SELECT mg.media_id, 'restriction_depends'::TEXT, rem.name
    FROM removed_groups rem
    INNER JOIN media.media_group mg
        ON mg.group_id = rem.group_id
    INNER JOIN media.category_media cm
        ON cm.media_id = mg.media_id
        AND cm.category_id = _category_id;

    -- RETURN QUERY sets FOUND when it produced a row: any problem ends the call
    -- here, with every problem in the result and nothing changed
    IF FOUND THEN
        RETURN;
    END IF;

    SELECT ARRAY_AGG(cg.group_id)
    INTO _before
    FROM media.category_group cg
    WHERE cg.category_id = _category_id;

    _viewers := ARRAY(SELECT uc.user_id FROM media.user_category uc WHERE uc.category_id = _category_id);

    DELETE FROM media.category_group cg
    WHERE cg.category_id = _category_id
        AND cg.group_id <> ALL(_group_ids);

    INSERT INTO media.category_group
    (
        category_id,
        group_id,
        created,
        created_by
    )
    SELECT
        _category_id,
        g.id,
        NOW(),
        _user_id
    FROM media.group g
    WHERE g.id = ANY(_group_ids)
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.category_group cg
            WHERE cg.category_id = _category_id
                AND cg.group_id = g.id
        );

    PERFORM media.mark_access_changed
    (
        ARRAY
        (
            SELECT v.id
            FROM UNNEST(_viewers) AS v(id)

            EXCEPT

            SELECT uc.user_id
            FROM media.user_category uc
            WHERE uc.category_id = _category_id
        )
    );

    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    SELECT
        _user_id,
        'category.set_groups',
        'category',
        _category_id,
        JSONB_BUILD_OBJECT('from', change.before, 'to', change.after)
    FROM
    (
        SELECT
            media.describe_groups(_before) AS before,
            media.describe_groups(_group_ids) AS after
    ) change
    WHERE change.before <> change.after;

    UPDATE media.category c
    SET modified = NOW(),
        modified_by = _user_id
    WHERE c.id = _category_id;

    RETURN QUERY SELECT NULL::UUID, 'applied'::TEXT, NULL::TEXT;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_category_groups
    TO maw_media;
