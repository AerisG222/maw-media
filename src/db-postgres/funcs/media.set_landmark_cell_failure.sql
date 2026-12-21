-- records that looking up one cell failed, and when it may be tried again.
--
-- the wait doubles with each failure - an hour, then two, four, and so on - and
-- is capped at a week, so a cell the api keeps refusing stops costing requests
-- without ever being given up on.  a cell that had succeeded before keeps its
-- looked_up and its landmarks: a failed refresh is not a reason to stop showing
-- what was found.
--
-- returns 0 on success, 1 if the caller is not an admin.
CREATE OR REPLACE FUNCTION media.set_landmark_cell_failure
(
    _user_id UUID,
    _cell_latitude NUMERIC(5, 3),
    _cell_longitude NUMERIC(6, 3),
    _error TEXT
)
RETURNS INTEGER
AS $$
BEGIN
    IF NOT (SELECT * FROM media.get_is_admin(_user_id)) THEN
        RAISE NOTICE 'not authorized - user % is not an admin!', _user_id;
        RETURN 1;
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
        NULL,
        1,
        NOW() + INTERVAL '1 hour',
        LEFT(_error, 1000)
    )
    ON CONFLICT (cell_latitude, cell_longitude) DO UPDATE
        SET attempts = lc.attempts + 1,
            next_attempt = NOW() + LEAST(INTERVAL '1 hour' * POWER(2, lc.attempts), INTERVAL '7 days'),
            error = LEFT(_error, 1000);

    RETURN 0;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.set_landmark_cell_failure
    TO maw_media;
