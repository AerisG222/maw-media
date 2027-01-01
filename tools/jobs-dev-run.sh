#!/bin/bash
# runs one pass of a job (src/MawMedia.Jobs) against the dev database, with the same
# env file the dev api loads (media-dev-start.sh).  run from tools/:
#
#     ./jobs-dev-run.sh archive-uploads      sends to aws - needs MAW_MEDIA_Archive__Region, __AccessKeyId and
#                                            __SecretAccessKey in the env file.  give dev a bucket of its own
#                                            (MAW_MEDIA_Archive__Bucket): what is sent can not be taken back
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

dotnet run --project ../src/MawMedia.Jobs/MawMedia.Jobs.csproj --launch-profile "${JOB}"
