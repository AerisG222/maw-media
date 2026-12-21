-- records what wikidata says about some landmark classes: their english label
-- and their direct parents (P279).  _classes is a json array of
--   { "id": "Q4989906", "label": "monument", "parents": ["Q811979", "Q838948"] }
--
-- an admin's hidden_override is never touched - refetching a class must not undo
-- a decision someone made about it.
--
-- returns 0 on success, 1 if the caller is not an admin, 2 if _classes is not a
-- json array.
CREATE OR REPLACE FUNCTION media.set_landmark_classes
(
    _user_id UUID,
    _classes JSONB
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT (SELECT * FROM media.get_is_admin(_user_id)) THEN
        RAISE NOTICE 'not authorized - user % is not an admin!', _user_id;
        RETURN 1;
    END IF;

    IF _classes IS NULL OR JSONB_TYPEOF(_classes) <> 'array' THEN
        RAISE NOTICE 'classes must be a json array';
        RETURN 2;
    END IF;

    INSERT INTO media.landmark_class AS c
    (
        wikidata_id,
        label,
        parents,
        fetched
    )
    SELECT DISTINCT ON (p.id)
        p.id,
        p.label,
        COALESCE(p.parents, '{}'),
        NOW()
    FROM JSONB_TO_RECORDSET(_classes) AS p (
        id TEXT,
        label TEXT,
        parents TEXT[]
    )
    ORDER BY p.id
    ON CONFLICT (wikidata_id) DO UPDATE
        SET label = EXCLUDED.label,
            parents = EXCLUDED.parents,
            fetched = EXCLUDED.fetched;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_landmark_classes
    TO maw_media;
