-- brings search up to date with what has changed since it was last built.  the api does this a
-- little after a category is renamed or photos go into one (SearchRefresher), and the nightly
-- maintenance does the rest.
--
-- CONCURRENTLY, so that nobody searching waits for it.
CREATE OR REPLACE FUNCTION media.refresh_category_search()
RETURNS VOID
AS $$
BEGIN
    REFRESH MATERIALIZED VIEW CONCURRENTLY media.category_search;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.refresh_category_search
    TO maw_media;
