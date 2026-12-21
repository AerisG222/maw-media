-- the one definition of whether a landmark class is worth showing.
--
-- an admin's override wins.  otherwise a class is hidden when it, one of its
-- parents, or one of its grandparents is in media.landmark_hidden_class - two
-- levels and no further, because above that wikidata's classes reach
-- 'occurrence' and 'organization' from 'building' and 'monument' alike (see
-- media.landmark_class).
--
-- a class not fetched yet (parents null) is judged on itself alone, and moves
-- under the rule once the worker has fetched it.
CREATE OR REPLACE VIEW media.landmark_class_hidden AS
    SELECT
        c.wikidata_id AS class_id,
        COALESCE(
            c.hidden_override,
            EXISTS (
                SELECT 1
                FROM media.landmark_hidden_class h
                WHERE h.wikidata_id = c.wikidata_id
                    OR h.wikidata_id = ANY (c.parents)
                    OR EXISTS (
                        SELECT 1
                        FROM media.landmark_class p
                        WHERE p.wikidata_id = ANY (c.parents)
                            AND h.wikidata_id = ANY (p.parents)
                    )
            )
        ) AS hidden
    FROM media.landmark_class c;

GRANT SELECT
ON media.landmark_class_hidden
TO maw_media;
