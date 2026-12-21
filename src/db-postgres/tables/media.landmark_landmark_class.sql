-- which classes each landmark is an instance of (wikidata P31).  a landmark
-- usually has one or two; Big Ben has six.  replaced wholesale each time the
-- landmark is looked up again.
CREATE TABLE IF NOT EXISTS media.landmark_landmark_class (
    landmark_id TEXT NOT NULL,
    class_id TEXT NOT NULL,

    CONSTRAINT pk_media_landmark_landmark_class
    PRIMARY KEY (landmark_id, class_id),

    CONSTRAINT fk_media_landmark_landmark_class$media_landmark
    FOREIGN KEY (landmark_id)
    REFERENCES media.landmark(wikidata_id),

    CONSTRAINT fk_media_landmark_landmark_class$media_landmark_class
    FOREIGN KEY (class_id)
    REFERENCES media.landmark_class(wikidata_id)
);

GRANT SELECT, INSERT, DELETE
ON media.landmark_landmark_class
TO maw_media;
