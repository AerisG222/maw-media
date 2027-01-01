-- how the work on uploaded files is going, for an admin: see docs/content-management.md, section 5.2.
--
--   stages       all four, with something to do or not
--     waiting      also those being tried again, which are in retrying too
--     claimed      somebody is at it, or was when they were switched off
--     oldest       when the one that has waited longest was made
--   processors   whoever asked for work lately.  is_current: makes files as _settings_version says, or
--                it is given nothing.  is_silent: should have asked again by now, as it waits for
--                5 minutes at the very most.  working_on: the stages it has claims in
--   failures     given up on, the latest first.  200 at most: with that many it is not the files, and
--                stages has how many there are.  media_id is null where there is nothing to show yet
--   archive      second copies, of what is to have one (views/media.upload_to_archive.sql).  failed are
--                those waiting that did not work the last time, and error is why one of them did not.
--                is_late: something has waited for a day, when the job runs every few minutes, so it is
--                not running, or is not getting anywhere
--
-- jsonb for the reason media.get_admin_summary gives.  the shape is MawMedia.Models.ProcessingStatus,
-- which refuses to load if a key is missing.
--
-- admin only; anyone else gets null.
CREATE OR REPLACE FUNCTION media.get_processing_status
(
    _user_id UUID,
    _settings_version INTEGER
)
RETURNS JSONB
AS $$
DECLARE
    -- an instant as nodatime reads one, whatever the session's time zone
    _instant CONSTANT TEXT := 'YYYY-MM-DD"T"HH24:MI:SS"Z"';
BEGIN
    IF NOT media.get_is_admin(_user_id) THEN
        RAISE NOTICE 'not authorized - user % is not an admin!', _user_id;
        RETURN NULL;
    END IF;

    RETURN jsonb_build_object(
        'stages', (
            SELECT jsonb_agg(
                jsonb_build_object(
                    'stage', s.stage,
                    'waiting', t.waiting,
                    'retrying', t.retrying,
                    'claimed', t.claimed,
                    'failed', t.failed,
                    'oldest', to_char(t.oldest AT TIME ZONE 'UTC', _instant)
                )
                ORDER BY s.stage
            )
            FROM generate_series(1, 4) AS s(stage)
            CROSS JOIN LATERAL
            (
                SELECT
                    COUNT(1) FILTER (WHERE x.status = 'waiting') AS waiting,
                    COUNT(1) FILTER (WHERE x.status = 'waiting' AND x.attempts > 0) AS retrying,
                    COUNT(1) FILTER (WHERE x.status = 'claimed') AS claimed,
                    COUNT(1) FILTER (WHERE x.status = 'failed') AS failed,
                    MIN(x.created) FILTER (WHERE x.status = 'waiting') AS oldest
                FROM media.processing_task x
                WHERE x.stage = s.stage
                    AND x.status <> 'done'
            ) t
        ),

        'processors', (
            SELECT COALESCE(
                jsonb_agg(
                    jsonb_build_object(
                        'name', p.name,
                        'stages', to_jsonb(p.stages),
                        'is_current', p.settings_version = _settings_version,
                        'is_silent', p.last_seen < NOW() - INTERVAL '10 minutes',
                        'last_seen', to_char(p.last_seen AT TIME ZONE 'UTC', _instant),
                        'working_on', (
                            SELECT COALESCE(jsonb_agg(t.stage ORDER BY t.stage), '[]')
                            FROM media.processing_task t
                            WHERE t.status = 'claimed'
                                AND t.claimed_by = p.name
                                AND t.available_at > NOW()
                        )
                    )
                    ORDER BY p.name
                ),
                '[]'
            )
            FROM media.processor p
        ),

        'failures', (
            SELECT COALESCE(
                jsonb_agg(
                    jsonb_build_object(
                        'id', f.id,
                        'stage', f.stage,
                        'file_name', f.file_name,
                        'file_size', f.file_size,
                        'user_name', f.user_name,
                        'media_id', f.media_id,
                        'category_name', f.category_name,
                        'category_year', f.category_year,
                        'category_slug', f.category_slug,
                        'error', f.error,
                        'claimed_by', f.claimed_by,
                        'finished', to_char(f.finished AT TIME ZONE 'UTC', _instant)
                    )
                    ORDER BY f.finished DESC, f.id
                ),
                '[]'
            )
            FROM
            (
                SELECT
                    t.id,
                    t.stage,
                    up.file_name,
                    up.file_size,
                    u.name AS user_name,
                    t.media_id,
                    c.name AS category_name,
                    c.year AS category_year,
                    c.slug AS category_slug,
                    t.error,
                    t.claimed_by,
                    t.finished
                FROM media.processing_task t
                LEFT OUTER JOIN media.upload up
                    ON up.id = t.upload_id
                LEFT OUTER JOIN media.category c
                    ON c.id = up.category_id
                LEFT OUTER JOIN media.user u
                    ON u.id = t.user_id
                WHERE t.status = 'failed'
                ORDER BY t.finished DESC, t.id
                LIMIT 200
            ) f
        ),

        'archive', (
            SELECT jsonb_build_object(
                'waiting', COUNT(1),
                'bytes', COALESCE(SUM(a.file_size), 0),
                'failed', COUNT(a.archive_error),
                'error', MIN(a.archive_error),
                'oldest', to_char(MIN(a.since) AT TIME ZONE 'UTC', _instant),
                'is_late', COALESCE(MIN(a.since) < NOW() - INTERVAL '1 day', FALSE),
                'archived', (SELECT COUNT(1) FROM media.upload up WHERE up.archived IS NOT NULL),
                'last_archived', (SELECT to_char(MAX(up.archived) AT TIME ZONE 'UTC', _instant) FROM media.upload up)
            )
            FROM media.upload_to_archive a
        )
    );
END;
$$ LANGUAGE plpgsql STABLE;

GRANT EXECUTE
    ON FUNCTION media.get_processing_status
    TO maw_media;
