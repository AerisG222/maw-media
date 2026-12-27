-- every landmark class that a landmark carries, with how many carry it and what
-- is decided about it - the list noise is pruned from (docs/landmarks.md,
-- phase 5).  most common first, since those are the ones worth deciding.
--
-- only the classes landmarks are instances of: their parents and grandparents
-- matter to the rule but are never shown on a card, so there is nothing to
-- decide about them here.
--
--   hidden           what applies now - the override if there is one, else the rule
--   hidden_by_rule   what the deny list alone says
--   hidden_override  somebody's decision, null when none
--   gone             the class means its landmark is gone (media.landmark_class_gone);
--                    not overridable, and shown so the list explains itself
--
-- needs place:edit; anyone without it gets no rows.
CREATE OR REPLACE FUNCTION media.get_landmark_classes
(
    _user_id UUID
)
RETURNS TABLE
(
    wikidata_id TEXT,
    label TEXT,
    landmark_count INTEGER,
    hidden BOOLEAN,
    hidden_by_rule BOOLEAN,
    hidden_override BOOLEAN,
    gone BOOLEAN
)
AS $$
#variable_conflict use_column
BEGIN
    IF NOT media.has_permission(_user_id, 'place:edit') THEN
        RAISE NOTICE 'not authorized - user % does not have place:edit', _user_id;
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        c.wikidata_id,
        c.label,
        n.landmark_count,
        h.hidden,
        h.hidden_by_rule,
        c.hidden_override,
        g.gone
    FROM media.landmark_class c
    INNER JOIN (
        SELECT llc.class_id, COUNT(*)::INTEGER AS landmark_count
        FROM media.landmark_landmark_class llc
        GROUP BY llc.class_id
    ) n
        ON n.class_id = c.wikidata_id
    INNER JOIN media.landmark_class_hidden h
        ON h.class_id = c.wikidata_id
    INNER JOIN media.landmark_class_gone g
        ON g.class_id = c.wikidata_id
    ORDER BY
        n.landmark_count DESC,
        c.label NULLS LAST,
        c.wikidata_id;
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_landmark_classes
    TO maw_media;
