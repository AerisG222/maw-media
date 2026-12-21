-- the wikidata classes landmarks are instances of (P31), and their parents, kept
-- just deep enough to decide which landmarks are worth showing - see
-- media.landmark_class_hidden.
--
-- parents is the class's direct superclasses (P279) and is null until the worker
-- has fetched it.  only two levels are ever fetched: a landmark's own classes and
-- their parents.  wikidata's upper classes are tangled enough that walking further
-- reaches 'occurrence' and 'organization' from nearly everything - 'building' and
-- 'monument' included - so a deeper walk would hide every landmark there is.
--
-- hidden_override is an admin's word on one class and always beats the rule.
-- null leaves it to the rule.
--
-- see docs/landmarks.md
CREATE TABLE IF NOT EXISTS media.landmark_class (
    wikidata_id TEXT NOT NULL,
    label TEXT,
    parents TEXT[],
    fetched TIMESTAMPTZ,
    hidden_override BOOLEAN,
    override_by UUID,
    override_date TIMESTAMPTZ,

    CONSTRAINT pk_media_landmark_class
    PRIMARY KEY (wikidata_id),

    CONSTRAINT ck_media_landmark_class$wikidata_id
    CHECK (wikidata_id ~ '^Q[0-9]+$'),

    CONSTRAINT fk_media_landmark_class$media_user$override
    FOREIGN KEY (override_by)
    REFERENCES media.user(id)
);

GRANT SELECT, INSERT, UPDATE
ON media.landmark_class
TO maw_media;
