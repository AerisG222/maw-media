-- the metadata of a file, less whatever says where it was taken.
--
-- metadata is as exiftool writes it: an object for each block of the file, each with a
-- field for each tag.  a position is in more of them than one would think - EXIF, Composite,
-- MakerNotes and QuickTime have all been seen to hold one - so this goes by the name of the
-- field, in every block, and takes a few harmless ones with it.  IPTC goes whole: it is there
-- for captions, and says where in words.
CREATE OR REPLACE FUNCTION media.strip_locations
(
    _metadata JSONB
)
RETURNS JSONB
AS $$
    SELECT CASE
        WHEN JSONB_TYPEOF(_metadata) <> 'object' THEN NULL
        ELSE COALESCE
        (
            (
                SELECT JSONB_OBJECT_AGG
                (
                    block.key,
                    CASE
                        WHEN JSONB_TYPEOF(block.value) <> 'object' THEN block.value
                        ELSE COALESCE
                        (
                            (
                                SELECT JSONB_OBJECT_AGG(field.key, field.value)
                                FROM JSONB_EACH(block.value) field
                                WHERE field.key !~* '(gps|location|latitude|longitude|coordinates|city|country|province|state|geo)'
                            ),
                            '{}'::JSONB
                        )
                    END
                )
                FROM JSONB_EACH(_metadata) block
                WHERE block.key <> 'IPTC'
                    AND block.key !~* '(gps|location|latitude|longitude|coordinates|city|country|province|state|geo)'
            ),
            '{}'::JSONB
        )
    END;
$$ LANGUAGE sql IMMUTABLE;

GRANT EXECUTE
    ON FUNCTION media.strip_locations
    TO maw_media;
