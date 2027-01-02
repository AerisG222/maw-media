#!/bin/bash
# runs one pass of a job (src/MawMedia.Jobs) against the dev database, with the same
# env file the dev api loads (media-dev-start.sh).  run from tools/:
#
#     ./jobs-dev-run.sh archive-uploads      sends to aws, and asks first - needs MAW_MEDIA_Archive__Bucket, a bucket
#                                            made for testing, and __Region, __AccessKeyId and
#                                            __SecretAccessKey in the env file.  production's bucket is refused.
#                                            __StorageClass=STANDARD saves paying for 180 days
#     ./jobs-dev-run.sh location-correction
#     ./jobs-dev-run.sh landmarks            calls wikipedia / wikidata
#     ./jobs-dev-run.sh reverse-geocode      calls google - needs MAW_MEDIA_ReverseGeocode__GoogleApiKey
#                                            in the env file, and counts against the key's quota
ENV_FILE="/home/mmorano/maw-media/dev/media-env/maw-media.env"
JOB="${1:?usage: jobs-dev-run.sh [archive-uploads | landmarks | location-correction | reverse-geocode]}"

function load_dotenv(){
    # https://stackoverflow.com/a/66118031/134904
    source <(cat $1 | sed -e '/^#/d;/^\s*$/d' -e "s/'/'\\\''/g" -e "s/=\(.*\)/='\1'/g")
}

set -o allexport
[ -f "${ENV_FILE}" ] && load_dotenv "${ENV_FILE}"
set +o allexport

# what is sent is paid for, and can not be taken back with the key that sent it
if [ "${JOB}" = "archive-uploads" ]; then
    BUCKET="${MAW_MEDIA_Archive__Bucket}"

    if [ -z "${BUCKET}" ]; then
        echo "Nothing sent: dev has no bucket (MAW_MEDIA_Archive__Bucket)." >&2
        exit 1
    fi

    if [ "${BUCKET}" = "mikeandwan-us-assets" ]; then
        echo "Nothing sent: ${BUCKET} is production's.  Use a bucket made for testing." >&2
        exit 1
    fi

    echo "This sends every published upload in the dev database that is not on aws yet to the bucket ${BUCKET}."
    read -rp "Type the name of the bucket to go on: " ANSWER

    if [ "${ANSWER}" != "${BUCKET}" ]; then
        echo "Nothing sent." >&2
        exit 1
    fi
fi

dotnet run --project ../src/MawMedia.Jobs/MawMedia.Jobs.csproj --launch-profile "${JOB}"
