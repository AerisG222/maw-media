-- groups as media.audit_event records them: [{"id": ..., "name": ...}], in name order.
--
-- without personal groups: they are never chosen, so nobody would know what one was
CREATE OR REPLACE FUNCTION media.describe_groups
(
    _group_ids UUID[]
)
RETURNS JSONB
AS $$
BEGIN
    RETURN COALESCE
    (
        (
            SELECT JSONB_AGG(JSONB_BUILD_OBJECT('id', g.id, 'name', g.name) ORDER BY g.name, g.id)
            FROM media.group g
            WHERE g.id = ANY(_group_ids)
                AND g.kind = 'normal'
        ),
        '[]'::JSONB
    );
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.describe_groups
    TO maw_media;
