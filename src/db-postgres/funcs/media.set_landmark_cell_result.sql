-- records one cell's successful lookup: the landmarks found, their classes, and
-- that the cell is done - in one transaction, so a cell is never marked looked up
-- with half its landmarks missing.
--
-- _landmarks is a json array, one element per landmark:
--   { "id": "Q886957", "title": "Pilgrim Monument", "latitude": 42.0526,
--     "longitude": -70.1888, "began": "1910-08-05", "began_precision": 11,
--     "ended": null, "ended_precision": null, "classes": ["Q4989906", "Q12518"] }
-- an empty array is a valid answer - a cell with nothing near it - and is
-- recorded like any other, so it is not asked again.
--
-- the cell's landmarks and each landmark's classes are replaced, not merged: a
-- lookup is the whole truth about that cell as of now.  a landmark already found
-- from another cell is updated in place.  classes are added as bare rows, for the
-- worker to fetch through media.get_landmark_classes_to_fetch.
--
-- returns 0 on success, 1 if the caller is not an admin, 2 if _landmarks is not
-- a json array.
CREATE OR REPLACE FUNCTION media.set_landmark_cell_result
(
    _user_id UUID,
    _cell_latitude NUMERIC(5, 3),
    _cell_longitude NUMERIC(6, 3),
    _landmarks JSONB
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT (SELECT * FROM media.get_is_admin(_user_id)) THEN
        RAISE NOTICE 'not authorized - user % is not an admin!', _user_id;
        RETURN 1;
    END IF;

    IF _landmarks IS NULL OR JSONB_TYPEOF(_landmarks) <> 'array' THEN
        RAISE NOTICE 'landmarks must be a json array';
        RETURN 2;
    END IF;

    INSERT INTO media.landmark_cell AS lc
    (
        cell_latitude,
        cell_longitude,
        looked_up,
        attempts,
        next_attempt,
        error
    )
    VALUES
    (
        _cell_latitude,
        _cell_longitude,
        NOW(),
        0,
        NULL,
        NULL
    )
    ON CONFLICT (cell_latitude, cell_longitude) DO UPDATE
        SET looked_up = NOW(),
            attempts = 0,
            next_attempt = NULL,
            error = NULL;

    INSERT INTO media.landmark AS l
    (
        wikidata_id,
        title,
        latitude,
        longitude,
        began,
        began_precision,
        ended,
        ended_precision,
        updated
    )
    SELECT
        p.id,
        p.title,
        p.latitude,
        p.longitude,
        p.began,
        p.began_precision,
        p.ended,
        p.ended_precision,
        NOW()
    FROM media.landmark_payload(_landmarks) p
    ON CONFLICT (wikidata_id) DO UPDATE
        SET title = EXCLUDED.title,
            latitude = EXCLUDED.latitude,
            longitude = EXCLUDED.longitude,
            began = EXCLUDED.began,
            began_precision = EXCLUDED.began_precision,
            ended = EXCLUDED.ended,
            ended_precision = EXCLUDED.ended_precision,
            updated = EXCLUDED.updated;

    INSERT INTO media.landmark_class (wikidata_id)
    SELECT DISTINCT UNNEST(p.classes)
    FROM media.landmark_payload(_landmarks) p
    ON CONFLICT (wikidata_id) DO NOTHING;

    DELETE FROM media.landmark_landmark_class llc
    USING media.landmark_payload(_landmarks) p
    WHERE llc.landmark_id = p.id;

    INSERT INTO media.landmark_landmark_class (landmark_id, class_id)
    SELECT DISTINCT p.id, UNNEST(p.classes)
    FROM media.landmark_payload(_landmarks) p;

    DELETE FROM media.landmark_cell_landmark
    WHERE cell_latitude = _cell_latitude
        AND cell_longitude = _cell_longitude;

    INSERT INTO media.landmark_cell_landmark (cell_latitude, cell_longitude, landmark_id)
    SELECT _cell_latitude, _cell_longitude, p.id
    FROM media.landmark_payload(_landmarks) p;

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_landmark_cell_result
    TO maw_media;
