-- a program asked for work, whether or not there is any, and whether or not it is given some.
CREATE OR REPLACE FUNCTION media.note_processor
(
    _name TEXT,
    _stages SMALLINT[],
    _settings_version INTEGER
)
RETURNS VOID
AS $$
BEGIN
    -- replaced by one of another name, or given up.  one that is only switched off is to be noticed
    DELETE FROM media.processor p
    WHERE p.last_seen < NOW() - INTERVAL '30 days'
        AND p.name <> _name;

    INSERT INTO media.processor AS p (name, stages, settings_version)
    VALUES (_name, _stages, _settings_version)
    ON CONFLICT (name)
    DO UPDATE SET
        stages = EXCLUDED.stages,
        settings_version = EXCLUDED.settings_version,
        last_seen = NOW();
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.note_processor
    TO maw_media;
