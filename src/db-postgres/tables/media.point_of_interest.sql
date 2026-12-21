CREATE TABLE IF NOT EXISTS media.point_of_interest (
    location_id UUID NOT NULL,
    type TEXT NOT NULL,
    name TEXT NOT NULL,

    CONSTRAINT pk_media_point_of_interest
    PRIMARY KEY (location_id, type),

    CONSTRAINT fk_media_point_of_interest$media_location
    FOREIGN KEY (location_id)
    REFERENCES media.location(id)
);

DO
$$
BEGIN
    IF NOT EXISTS
    (
        SELECT 1
        FROM pg_catalog.pg_indexes
        WHERE schemaname = 'media'
            AND tablename = 'point_of_interest'
            AND indexname = 'ix_media_point_of_interest$location_id'
    )
    THEN

        CREATE INDEX ix_media_point_of_interest$location_id
        ON media.point_of_interest(location_id);

    END IF;
END
$$;

GRANT SELECT, INSERT, DELETE
ON media.point_of_interest
TO maw_media;

-- 2026-12-21 - begin - grant update for media.set_point_of_interest
-- the table keeps one point of interest per type at a location, so a second of the
-- same type - google gives two tourist attractions at shibuya - is an UPDATE in
-- media.set_point_of_interest.  without the grant that failed, rolled back the
-- location's whole metadata save, and left it to be geocoded again every night.
GRANT UPDATE
ON media.point_of_interest
TO maw_media;
-- 2026-12-21 - end - grant update for media.set_point_of_interest
