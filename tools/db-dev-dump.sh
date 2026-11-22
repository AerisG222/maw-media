#!/bin/bash
source "$(dirname "$0")/pg-image.sh"
PSQLUSER=postgres
DB=maw_media

podman run --rm \
    --pod pod-maw-media \
    --name dev-media-pg-dumpall \
    --env "POSTGRES_PASSWORD_FILE=/secrets/psql-${PSQLUSER}" \
    --volume "/home/mmorano/maw-media/dev/pg-secrets:/secrets" \
    "${PG_IMAGE}" \
        pg_dumpall \
            -h localhost \
            -U "${PSQLUSER}" \
            --roles-only \
    > roles.dev.dump

podman run --rm \
    --pod pod-maw-media \
    --name dev-media-pg-dump \
    --env "POSTGRES_PASSWORD_FILE=/secrets/psql-${PSQLUSER}" \
    --volume "/home/mmorano/maw-media/dev/pg-secrets:/secrets" \
    "${PG_IMAGE}" \
        pg_dump \
            -Fc \
            -h localhost \
            -U "${PSQLUSER}" \
            -d "${DB}" \
    > maw_media.dev.dump
