-- the landmark worker's memory: one row per cell it has tried.  a cell is a
-- coordinate rounded to three decimal places - about 110 m by 80 m in new
-- england - and the unit of lookup, so the 16,068 locations cost 3,648 requests
-- rather than one each.  media.get_landmark_cells_to_lookup works the queue out
-- from the media themselves; this table only records what happened.
--
-- looked_up is the last success, and stays set through a failed refresh so the
-- landmarks already found keep being shown.  attempts counts failures since that
-- success and next_attempt is when the next may be tried - the backoff that stops
-- one bad cell holding up the rest.
--
-- see docs/landmarks.md
CREATE TABLE IF NOT EXISTS media.landmark_cell (
    cell_latitude NUMERIC(5, 3) NOT NULL,
    cell_longitude NUMERIC(6, 3) NOT NULL,
    looked_up TIMESTAMPTZ,
    attempts INTEGER NOT NULL,
    next_attempt TIMESTAMPTZ,
    error TEXT,

    CONSTRAINT pk_media_landmark_cell
    PRIMARY KEY (cell_latitude, cell_longitude)
);

GRANT SELECT, INSERT, UPDATE
ON media.landmark_cell
TO maw_media;
