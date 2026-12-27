-- one thing somebody may be allowed to do.  a fixed list: each is checked by name in a
-- function, so a row nothing checks would mean nothing.  seeded, and never written by
-- the api.  MawMedia.Models.Permissions has the same codes, and a test compares them.
--
-- see docs/content-management.md, section 3.1
CREATE TABLE IF NOT EXISTS media.permission (
    code TEXT NOT NULL,
    label TEXT NOT NULL,
    description TEXT NOT NULL,
    sort_order SMALLINT NOT NULL,

    CONSTRAINT pk_media_permission
    PRIMARY KEY (code)
);

GRANT SELECT
ON media.permission
TO maw_media;
