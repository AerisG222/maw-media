-- landmark classes that mean the thing is no longer there: a landmark with *any*
-- of these classes - or one whose parent or grandparent is one - is not shown.
--
-- the opposite of media.landmark_hidden_class's "every class" rule, on purpose.
-- the Alhambra Theatre in london is a theatre building *and* a destroyed
-- building or structure, and the first must not outvote the second.  a type
-- hides noise only when nothing better can be said for the landmark; a "gone"
-- class settles it.
--
-- needed because media.landmark_existed can only rule out what wikidata dates,
-- and most of what has gone has no demolition date (2026-12-21: Wyld's Great
-- Globe, the Alhambra Theatre, the Royal Panopticon in leicester square were all
-- listed as standing).  wikidata's own "former ..." classes say it instead.
--
-- only for a landmark with no end date: a gone class stands in for the missing
-- date, it does not replace a real one.  the World Trade Center towers are
-- destroyed buildings with an end date of 2001, and a photograph from 1995 must
-- still name them - media.landmark_existed decides those by the photograph's
-- date.  of the 104 dev landmarks these classes catch, 47 have an end date and
-- are left to it.  the cost: something photographed while it stood, then
-- demolished without wikidata recording when, is not named on that photograph.
--
-- seeded from seed/media.landmark_gone_class.sql; add to the seed, not here.
-- unlike the deny list there is no admin override: whether something still
-- stands is not a matter of taste.  see docs/landmarks.md
CREATE TABLE IF NOT EXISTS media.landmark_gone_class (
    wikidata_id TEXT NOT NULL,
    label TEXT NOT NULL,
    example TEXT NOT NULL,

    CONSTRAINT pk_media_landmark_gone_class
    PRIMARY KEY (wikidata_id),

    CONSTRAINT ck_media_landmark_gone_class$wikidata_id
    CHECK (wikidata_id ~ '^Q[0-9]+$')
);

GRANT SELECT
ON media.landmark_gone_class
TO maw_media;
