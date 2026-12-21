-- whether each landmark class means its landmark is gone: the class, a parent or
-- a grandparent is in media.landmark_gone_class.  the same two levels
-- media.landmark_class_hidden walks, for the same reason - see that view and
-- docs/landmarks.md, "Which types are shown".
CREATE OR REPLACE VIEW media.landmark_class_gone AS
    SELECT
        c.wikidata_id AS class_id,
        EXISTS (
            SELECT 1
            FROM media.landmark_gone_class g
            WHERE g.wikidata_id = c.wikidata_id
                OR g.wikidata_id = ANY (c.parents)
                OR EXISTS (
                    SELECT 1
                    FROM media.landmark_class p
                    WHERE p.wikidata_id = ANY (c.parents)
                        AND g.wikidata_id = ANY (p.parents)
                )
        ) AS gone
    FROM media.landmark_class c;

GRANT SELECT
ON media.landmark_class_gone
TO maw_media;
