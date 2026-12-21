-- the deny list: a landmark class that is one of these, or whose parent or
-- grandparent is, is not worth showing.  shown unless hidden, the same approach
-- as the station filter that was used on google's points of interest, so a class
-- nobody thought of is shown rather than silently dropped.
--
-- seeded from seed/media.landmark_hidden_class.sql, each with the trial landmark
-- that justified it.  add to the seed, not here.
CREATE TABLE IF NOT EXISTS media.landmark_hidden_class (
    wikidata_id TEXT NOT NULL,
    label TEXT NOT NULL,
    example TEXT NOT NULL,

    CONSTRAINT pk_media_landmark_hidden_class
    PRIMARY KEY (wikidata_id),

    CONSTRAINT ck_media_landmark_hidden_class$wikidata_id
    CHECK (wikidata_id ~ '^Q[0-9]+$')
);

GRANT SELECT
ON media.landmark_hidden_class
TO maw_media;
