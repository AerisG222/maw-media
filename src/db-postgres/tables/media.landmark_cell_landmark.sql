-- what one cell's lookup found.  replaced wholesale on each successful lookup, so
-- a landmark whose article lost its coordinates drops out of that cell.
CREATE TABLE IF NOT EXISTS media.landmark_cell_landmark (
    cell_latitude NUMERIC(5, 3) NOT NULL,
    cell_longitude NUMERIC(6, 3) NOT NULL,
    landmark_id TEXT NOT NULL,

    CONSTRAINT pk_media_landmark_cell_landmark
    PRIMARY KEY (cell_latitude, cell_longitude, landmark_id),

    CONSTRAINT fk_media_landmark_cell_landmark$media_landmark_cell
    FOREIGN KEY (cell_latitude, cell_longitude)
    REFERENCES media.landmark_cell(cell_latitude, cell_longitude),

    CONSTRAINT fk_media_landmark_cell_landmark$media_landmark
    FOREIGN KEY (landmark_id)
    REFERENCES media.landmark(wikidata_id)
);

GRANT SELECT, INSERT, DELETE
ON media.landmark_cell_landmark
TO maw_media;
