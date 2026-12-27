-- somebody's decision about one landmark class: true hides it, false shows it
-- whatever the deny list says, null hands it back to the rule.  this is how noise
-- is pruned as it is noticed (docs/landmarks.md).
--
-- returns 0 on success, 1 if the caller does not have place:edit, 2 if the class is not
-- known.
CREATE OR REPLACE FUNCTION media.set_landmark_class_hidden
(
    _user_id UUID,
    _class_id TEXT,
    _hidden BOOLEAN
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT media.has_permission(_user_id, 'place:edit') THEN
        RAISE NOTICE 'not authorized - user % does not have place:edit', _user_id;
        RETURN 1;
    END IF;

    UPDATE media.landmark_class
        SET hidden_override = _hidden,
            override_by = CASE WHEN _hidden IS NULL THEN NULL ELSE _user_id END,
            override_date = CASE WHEN _hidden IS NULL THEN NULL ELSE NOW() END
        WHERE wikidata_id = _class_id;

    IF NOT FOUND THEN
        RAISE NOTICE 'landmark class % not found', _class_id;
        RETURN 2;
    END IF;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_landmark_class_hidden
    TO maw_media;
