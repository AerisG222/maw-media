-- who changed what, latest first; about one user, group, role, category or photo when
-- _subject_id is given.
--
-- an admin sees all of it.  somebody else with user:manage sees changes to people only: the
-- rest names categories they may not know of.
--
-- subject_name is what it is called now, and null when it is gone or, like a photo, has no
-- name.
CREATE OR REPLACE FUNCTION media.get_audit_events
(
    _user_id UUID,
    _subject_id UUID DEFAULT NULL,
    _offset INTEGER DEFAULT 0,
    _limit INTEGER DEFAULT 50
)
RETURNS TABLE
(
    id UUID,
    created TIMESTAMPTZ,
    user_id UUID,
    user_name TEXT,
    action TEXT,
    subject_type TEXT,
    subject_id UUID,
    subject_name TEXT,
    detail TEXT
)
AS $$
DECLARE
    _is_admin BOOLEAN = media.get_is_admin(_user_id);
BEGIN
    IF NOT media.has_permission(_user_id, 'user:manage') THEN
        RETURN;
    END IF;

    RETURN QUERY
    SELECT
        ae.id,
        ae.created,
        ae.user_id,
        actor.name,
        ae.action,
        ae.subject_type,
        ae.subject_id,
        CASE ae.subject_type
            WHEN 'user' THEN (SELECT u.name FROM media.user u WHERE u.id = ae.subject_id)
            WHEN 'group' THEN (SELECT g.name FROM media.group g WHERE g.id = ae.subject_id)
            WHEN 'role' THEN (SELECT r.name FROM media.role r WHERE r.id = ae.subject_id)
            WHEN 'category' THEN (SELECT c.name FROM media.category c WHERE c.id = ae.subject_id)
        END,
        ae.detail::TEXT
    FROM media.audit_event ae
    INNER JOIN media.user actor
        ON actor.id = ae.user_id
    WHERE (_is_admin OR ae.subject_type IN ('user', 'sign_in'))
        AND (_subject_id IS NULL OR ae.subject_id = _subject_id)
    -- the ids are v7, so in the order they were made
    ORDER BY ae.id DESC
    OFFSET _offset
    LIMIT _limit;
END;
$$ LANGUAGE plpgsql;

GRANT EXECUTE
    ON FUNCTION media.get_audit_events
    TO maw_media;
