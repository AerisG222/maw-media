-- the wanted slug, or the first of slug-2, slug-3 ... that no other category in that year
-- has: a category is addressed by its year and slug together.
--
-- the other may be one the caller cannot see, so the number tells them that something of
-- that name exists.  that is accepted: refusing the name would say the same, and leave them
-- unable to use it.
--
-- waits for anybody else doing this until they are done, or two could be given the same one.
CREATE OR REPLACE FUNCTION media.find_category_slug
(
    _category_id UUID,
    _slug TEXT,
    _effective_date DATE
)
RETURNS TEXT
AS $$
DECLARE
    _candidate TEXT = _slug;
    _number INTEGER = 1;
BEGIN
    PERFORM PG_ADVISORY_XACT_LOCK(HASHTEXTEXTENDED('media.category.slug', 0));

    WHILE EXISTS
    (
        SELECT 1
        FROM media.category c
        WHERE c.year = EXTRACT(YEAR FROM _effective_date)::SMALLINT
            AND c.slug = _candidate
            AND c.id <> _category_id
    )
    LOOP
        _number := _number + 1;
        _candidate := _slug || '-' || _number;
    END LOOP;

    RETURN _candidate;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.find_category_slug
    TO maw_media;
