-- a named thing that stands somewhere - a statue, a church, a bridge - as
-- wikipedia and wikidata describe it.  found by media.landmark_cell lookups and
-- shared between them: one row per wikidata item, however many cells it is near.
--
-- only what the database has to reason with is kept: the name, where it stands,
-- and when it existed.  the overview a reader opens is fetched from wikipedia when
-- asked for, never stored, so it is never stale and never a copy to license.
--
-- began / ended are wikidata's inception or opening date and its demolition,
-- dissolution or closure date - the earliest of each kind it records - so a photo
-- can be matched to what stood there when it was taken.  each keeps wikidata's
-- precision (9 = year, 10 = month, 11 = day; lower is a decade or coarser), and
-- media.landmark_existed decides with it.  null is the common case for ended:
-- wikidata rarely records a demolition.
--
-- see docs/landmarks.md
CREATE TABLE IF NOT EXISTS media.landmark (
    wikidata_id TEXT NOT NULL,
    title TEXT NOT NULL,
    latitude NUMERIC(8, 6) NOT NULL,
    longitude NUMERIC(9, 6) NOT NULL,
    began DATE,
    began_precision SMALLINT,
    ended DATE,
    ended_precision SMALLINT,
    updated TIMESTAMPTZ NOT NULL,

    CONSTRAINT pk_media_landmark
    PRIMARY KEY (wikidata_id),

    CONSTRAINT ck_media_landmark$wikidata_id
    CHECK (wikidata_id ~ '^Q[0-9]+$')
);

GRANT SELECT, INSERT, UPDATE
ON media.landmark
TO maw_media;
