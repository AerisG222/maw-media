-- the landmarks worth showing: those with at least one class that is not
-- hidden, or with no classes at all.
--
-- hidden only when *every* class is hidden, because a landmark often carries a
-- business-like class beside the one that matters: the Criterion Theatre in Bar
-- Harbor is a movie theater (a business) and a theatre building, and the
-- building is why anyone would want it named.
CREATE OR REPLACE VIEW media.landmark_shown AS
    SELECT l.wikidata_id AS landmark_id
    FROM media.landmark l
    WHERE NOT EXISTS (
            SELECT 1
            FROM media.landmark_landmark_class llc
            WHERE llc.landmark_id = l.wikidata_id
        )
        OR EXISTS (
            SELECT 1
            FROM media.landmark_landmark_class llc
            INNER JOIN media.landmark_class_hidden h
                ON h.class_id = llc.class_id
            WHERE llc.landmark_id = l.wikidata_id
                AND NOT h.hidden
        );

GRANT SELECT
ON media.landmark_shown
TO maw_media;
