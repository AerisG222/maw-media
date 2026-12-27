-- restricts one or more media to the named groups, replacing any restriction they
-- already carry.  see tables/media.media_group.sql for what a restriction means.
--
-- all or nothing.  every media in the request is checked first, and if any of
-- them cannot be restricted, nothing changes and every problem found is returned
-- - not just the first.  a bulk restriction is a selection from a screen,
-- and applying the half that passed would leave a state nobody chose, then make
-- them work out which half that was.
--
-- one row per problem, or one 'applied' row per media when it succeeds:
--
--   not_admin          the caller neither has category:share nor owns any of these
--                      (alone, with no media id).  named for what it once meant, and kept as the api
--                      before this one knows it
--   no_media           no media were named (alone)
--   no_groups          no groups were named (alone).  an empty list would mean
--                      "visible to nobody", which is never what an empty picker
--                      meant - removing a restriction is media.clear_media_groups.  not so for
--                      somebody hiding only photos of their own: they keep seeing them,
--                      so for them it means "only me", and the admins
--   unknown_group      detail is the id of a group that does not exist, or is not
--                      known to the caller: neither one they could choose nor one a
--                      category holding the media is shared with (no media id)
--   not_found          no such media, or none the caller can see
--   group_not_granted  detail names a group that no category holding the media
--                      grants.  a restriction narrows a category and cannot widen
--                      it, so that group could never see the photo anyway - and a
--                      list made only of such groups would hide it from everyone.
--                      refused so the caller finds out now rather than when the
--                      photo goes missing
--   teaser             detail names the category whose tile this media is.  the
--                      teaser is shown to everyone who can see the category, so
--                      change it first - media.set_category_teaser refuses the
--                      reverse
--   place_cover        detail names the place whose cover this media is.  covers
--                      are served to every signed in caller without a per file
--                      check, so clear or change it first
--   applied            the restriction is in place
--
-- unless an admin is asking, the admin group is added to the list wherever the photo's
-- category has it, so that nobody hides a photo from the admins.
--
-- likewise a personal group the photo's category has, whoever is asking: nobody can hide a
-- photo from the person it belongs to, nor from whoever owns the category it is in.
--
-- the output column is affected_media_id rather than media_id: a plpgsql output
-- column is also a variable in the body, and one named like a table column would
-- make every reference to that column ambiguous.
CREATE OR REPLACE FUNCTION media.set_media_groups
(
    _user_id UUID,
    _media_ids UUID[],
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
    _changeable UUID[];
    -- pairs: this group stays on that media
    _kept_media UUID[];
    _kept_groups UUID[];
BEGIN
    _changeable := media.get_changeable_media(_user_id, _media_ids, 'category:share');

    IF NOT media.has_permission(_user_id, 'category:share') AND CARDINALITY(_changeable) = 0 THEN
        RETURN QUERY SELECT NULL::UUID, 'not_admin'::TEXT, NULL::TEXT;
        RETURN;
    END IF;

    IF COALESCE(ARRAY_LENGTH(_media_ids, 1), 0) = 0 THEN
        RETURN QUERY SELECT NULL::UUID, 'no_media'::TEXT, NULL::TEXT;
        RETURN;
    END IF;

    _group_ids := COALESCE(_group_ids, ARRAY[]::UUID[]);

    IF CARDINALITY(_group_ids) = 0
        AND
        (
            media.get_is_admin(_user_id)
            OR EXISTS
            (
                SELECT 1
                FROM media.media m
                WHERE m.id = ANY(_media_ids)
                    AND m.owner_id IS DISTINCT FROM _user_id
            )
        )
    THEN
        RETURN QUERY SELECT NULL::UUID, 'no_groups'::TEXT, NULL::TEXT;
        RETURN;
    END IF;

    RETURN QUERY
    WITH requested_media AS
    (
        SELECT DISTINCT m.id
        FROM UNNEST(_media_ids) AS m(id)
    ),
    requested_groups AS
    (
        -- name is null when there is no such group: a real one always has a name
        SELECT DISTINCT r.id, g.name
        FROM UNNEST(_group_ids) AS r(id)
        LEFT OUTER JOIN
        (
            SELECT gg.id, gg.name
            FROM media.get_groups(_user_id) gg

            UNION

            SELECT og.id, og.name
            FROM media.group og
            WHERE og.kind = 'normal'
                AND
                (
                    og.owner_id = _user_id
                    OR EXISTS
                    (
                        SELECT 1
                        FROM media.category_media cm
                        INNER JOIN media.category_group cg
                            ON cg.category_id = cm.category_id
                        WHERE cm.media_id = ANY(_changeable)
                            AND cg.group_id = og.id
                    )
                )
        ) g
            ON g.id = r.id
    )
    SELECT NULL::UUID, 'unknown_group'::TEXT, rr.id::TEXT
    FROM requested_groups rr
    WHERE rr.name IS NULL

    UNION ALL

    SELECT rm.id, 'not_found'::TEXT, NULL::TEXT
    FROM requested_media rm
    WHERE rm.id <> ALL(_changeable)

    UNION ALL

    SELECT rm.id, 'group_not_granted'::TEXT, rr.name
    FROM requested_media rm
    CROSS JOIN requested_groups rr
    WHERE rr.name IS NOT NULL
        AND rm.id = ANY(_changeable)
        AND NOT EXISTS
        (
            SELECT 1
            FROM media.category_media cm
            INNER JOIN media.category_group cg
                ON cg.category_id = cm.category_id
            WHERE cm.media_id = rm.id
                AND cg.group_id = rr.id
        )

    UNION ALL

    SELECT rm.id, 'teaser'::TEXT, c.name
    FROM requested_media rm
    INNER JOIN media.category_media cm
        ON cm.media_id = rm.id
        AND cm.is_teaser
    INNER JOIN media.category c
        ON c.id = cm.category_id
    WHERE rm.id = ANY(_changeable)

    UNION ALL

    SELECT rm.id, 'place_cover'::TEXT, p.name
    FROM requested_media rm
    INNER JOIN media.place p
        ON p.cover_media_id = rm.id
    WHERE rm.id = ANY(_changeable);

    -- RETURN QUERY sets FOUND when it produced a row, so any problem at all ends
    -- the call here, with every problem already in the result and nothing changed
    IF FOUND THEN
        RETURN;
    END IF;

    -- an admin sees everything, and would have no way to notice that they no longer do.  so
    -- when anybody else restricts a photo that the admin group sees through its category,
    -- the group goes on the list (docs/content-management.md, section 4.5).  so does the
    -- owner's own, whoever is asking
    SELECT ARRAY_AGG(kept.media_id), ARRAY_AGG(kept.group_id)
    INTO _kept_media, _kept_groups
    FROM
    (
        SELECT DISTINCT cm.media_id, cg.group_id
        FROM media.category_media cm
        INNER JOIN media.media m
            ON m.id = cm.media_id
        INNER JOIN media.category c
            ON c.id = cm.category_id
        INNER JOIN media.category_group cg
            ON cg.category_id = cm.category_id
        INNER JOIN media.group g
            ON g.id = cg.group_id
        WHERE cm.media_id = ANY(_media_ids)
            AND
            (
                (g.kind = 'personal' AND g.owner_id IN (m.owner_id, c.owner_id))
                OR (g.id = media.get_admin_group_id() AND NOT media.get_is_admin(_user_id))
            )
    ) kept;

    -- before the change, while what it replaces can still be read
    INSERT INTO media.audit_event (user_id, action, subject_type, subject_id, detail)
    SELECT
        _user_id,
        'media.set_groups',
        'media',
        change.media_id,
        JSONB_BUILD_OBJECT('from', change.before, 'to', change.after)
    FROM
    (
        SELECT
            m.id AS media_id,
            media.describe_groups(ARRAY_AGG(mg.group_id)) AS before,
            media.describe_groups
            (
                _group_ids || ARRAY
                (
                    SELECT k.group_id
                    FROM UNNEST(_kept_media, _kept_groups) AS k(media_id, group_id)
                    WHERE k.media_id = m.id
                )
            ) AS after
        FROM (SELECT DISTINCT x.id FROM UNNEST(_media_ids) AS x(id)) m
        LEFT OUTER JOIN media.media_group mg
            ON mg.media_id = m.id
        GROUP BY m.id
    ) change
    WHERE change.before <> change.after;

    DELETE FROM media.media_group mg
    WHERE mg.media_id = ANY(_media_ids);

    INSERT INTO media.media_group
    (
        media_id,
        group_id,
        created,
        created_by
    )
    SELECT
        wanted.media_id,
        wanted.group_id,
        NOW(),
        _user_id
    FROM
    (
        SELECT m.id AS media_id, g.id AS group_id
        FROM UNNEST(_media_ids) AS m(id)
        CROSS JOIN UNNEST(_group_ids) AS g(id)

        UNION

        SELECT k.media_id, k.group_id
        FROM UNNEST(_kept_media, _kept_groups) AS k(media_id, group_id)
    ) wanted;

    RETURN QUERY
    SELECT DISTINCT m.id, 'applied'::TEXT, NULL::TEXT
    FROM UNNEST(_media_ids) AS m(id);
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_media_groups
    TO maw_media;
