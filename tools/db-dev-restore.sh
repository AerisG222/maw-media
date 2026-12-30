#!/bin/bash
source "$(dirname "$0")/pg-image.sh"
PSQLUSER=postgres
DB=maw_media

podman run --rm \
    --pod pod-maw-media \
    --name dev-media-pg-load \
    --security-opt label=disable \
    --env "POSTGRES_PASSWORD_FILE=/secrets/psql-${PSQLUSER}" \
    --volume "/home/mmorano/maw-media/dev/pg-secrets:/secrets" \
    --volume "$(pwd):/input" \
    "${PG_IMAGE}" \
        psql \
            -h localhost \
            -U "${PSQLUSER}" \
            -X \
            -f /input/roles.dev.dump

podman run --rm \
    --pod pod-maw-media \
    --name dev-media-pg-load \
    --security-opt label=disable \
    --env "POSTGRES_PASSWORD_FILE=/secrets/psql-${PSQLUSER}" \
    --volume "/home/mmorano/maw-media/dev/pg-secrets:/secrets" \
    --volume "$(pwd):/input" \
    "${PG_IMAGE}" \
        pg_restore \
            -h localhost \
            -U "${PSQLUSER}" \
            -d postgres \
            --create \
            --clean \
            --if-exists \
            /input/maw_media.dev.dump

# the roles dump carries no passwords, so the restored svc_maw_media could not log in -
# give it the dev one.  psql reads the file itself so the password stays off the command line
podman run --rm -i \
    --pod pod-maw-media \
    --name dev-media-pg-load \
    --security-opt label=disable \
    --env "POSTGRES_PASSWORD_FILE=/secrets/psql-${PSQLUSER}" \
    --volume "/home/mmorano/maw-media/dev/pg-secrets:/secrets" \
    "${PG_IMAGE}" \
        psql \
            -h localhost \
            -U "${PSQLUSER}" \
            -d postgres \
            -X \
            -v ON_ERROR_STOP=1 \
<<'SQL'
\set pw `cat /secrets/psql-svc_maw_media`
ALTER ROLE svc_maw_media PASSWORD :'pw';
SQL
