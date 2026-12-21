-- great circle distance between two coordinates, in meters (haversine, on a
-- sphere of the earth's mean radius).  good to well under a meter at the few
-- hundred meters landmarks are matched over, which is far finer than a phone's
-- gps.  the schema had no distance helper before landmarks needed one.
CREATE OR REPLACE FUNCTION media.distance_meters
(
    _latitude1 NUMERIC,
    _longitude1 NUMERIC,
    _latitude2 NUMERIC,
    _longitude2 NUMERIC
)
RETURNS DOUBLE PRECISION
AS $$
    SELECT 2 * 6371008.8 * ASIN(SQRT(
        POWER(SIN(RADIANS(_latitude2 - _latitude1) / 2), 2)
        + COS(RADIANS(_latitude1)) * COS(RADIANS(_latitude2))
            * POWER(SIN(RADIANS(_longitude2 - _longitude1) / 2), 2)
    ));
$$ LANGUAGE sql IMMUTABLE STRICT PARALLEL SAFE;

GRANT EXECUTE
    ON FUNCTION media.distance_meters
    TO maw_media;
