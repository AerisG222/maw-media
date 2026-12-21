-- the compass bearing from the first coordinate to the second, in degrees from
-- true north, 0 up to but not including 360.  so a reader can be told a landmark
-- is to the north west, and so a photo that recorded which way the camera faced
-- can rank what was in front of it first (docs/landmarks.md, phase 6).
CREATE OR REPLACE FUNCTION media.bearing_degrees
(
    _latitude1 NUMERIC,
    _longitude1 NUMERIC,
    _latitude2 NUMERIC,
    _longitude2 NUMERIC
)
RETURNS DOUBLE PRECISION
AS $$
    SELECT b - 360 * FLOOR(b / 360)
    FROM (
        SELECT DEGREES(ATAN2(
            SIN(RADIANS(_longitude2 - _longitude1)) * COS(RADIANS(_latitude2)),
            COS(RADIANS(_latitude1)) * SIN(RADIANS(_latitude2))
                - SIN(RADIANS(_latitude1)) * COS(RADIANS(_latitude2))
                    * COS(RADIANS(_longitude2 - _longitude1))
        )) AS b
    ) x;
$$ LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE;

GRANT EXECUTE
    ON FUNCTION media.bearing_degrees
    TO maw_media;
