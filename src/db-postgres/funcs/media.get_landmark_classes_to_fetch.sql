-- the landmark classes the worker still has to fetch from wikidata (their label
-- and parents), so media.landmark_class_hidden can judge them.
--
-- two levels only: the classes landmarks are instances of, and those classes'
-- parents.  the grandparents the rule also checks are already named in the
-- parents' rows, so they never need fetching themselves - which is what keeps
-- this from walking up wikidata's whole class tree.  a landmark's own classes
-- come first, since they are what a reader's card depends on.
CREATE OR REPLACE FUNCTION media.get_landmark_classes_to_fetch
(
    _user_id UUID,
    _limit INTEGER
)
RETURNS TABLE
(
    wikidata_id TEXT
)
AS $$
#variable_conflict use_column
BEGIN
    IF NOT (SELECT * FROM media.get_is_admin(_user_id)) THEN
        RAISE NOTICE 'not authorized - user % is not an admin!', _user_id;
        RETURN;
    END IF;

    RETURN QUERY
    WITH used AS (
        SELECT DISTINCT llc.class_id AS id, 0 AS level
        FROM media.landmark_landmark_class llc
    ),
    parents AS (
        SELECT DISTINCT UNNEST(c.parents) AS id, 1 AS level
        FROM media.landmark_class c
        INNER JOIN used u
            ON u.id = c.wikidata_id
        WHERE c.parents IS NOT NULL
    ),
    wanted AS (
        SELECT id, MIN(level) AS level
        FROM (SELECT * FROM used UNION ALL SELECT * FROM parents) x
        GROUP BY id
    )
    SELECT w.id
    FROM wanted w
    LEFT OUTER JOIN media.landmark_class c
        ON c.wikidata_id = w.id
    WHERE c.fetched IS NULL
    ORDER BY w.level, w.id
    LIMIT _limit;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_landmark_classes_to_fetch
    TO maw_media;
