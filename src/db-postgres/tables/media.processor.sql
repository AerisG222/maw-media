-- the programs that ask for work (media.processing_task), and when each last did.  only for admins to
-- see that one has stopped, which otherwise shows only as files that never get done: nothing is
-- decided by what is in here.
--
-- written each time one asks, by media.note_processor, which also forgets those long gone
CREATE TABLE IF NOT EXISTS media.processor (
    -- what it calls itself
    name TEXT NOT NULL,
    -- the stages it takes, as in media.processing_task
    stages SMALLINT[] NOT NULL,
    -- how it makes files, which has to be how the api expects it: one left behind is given nothing
    settings_version INTEGER NOT NULL,
    created TIMESTAMPTZ NOT NULL DEFAULT NOW(),
    -- asked for work, or said that it is still at some
    last_seen TIMESTAMPTZ NOT NULL DEFAULT NOW(),

    CONSTRAINT pk_media_processor
    PRIMARY KEY (name)
);

GRANT SELECT, INSERT, UPDATE, DELETE
ON media.processor
TO maw_media;
