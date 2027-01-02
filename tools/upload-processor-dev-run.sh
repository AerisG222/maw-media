#!/bin/bash
# runs the upload processor (src/MawMedia.UploadProcessor) against the dev api, until ctrl-c.  it makes thumbnails and
# the like from what was uploaded.  run from tools/, with the dev api running (media-dev-start.sh):
#
#     ./upload-processor-dev-run.sh                   everything
#     ./upload-processor-dev-run.sh preview,view      as the quick one on the server
#     ./upload-processor-dev-run.sh play,rest         as the heavy one, which can take 12 GB for a 4K video
#
# it signs in as a program of its own, never as a person: deploy/README.md says how to make one in auth0.  its id and
# secret go in ENV_FILE, which is not the api's, as the api has no use for them:
#
#     MAW_MEDIA_UploadProcessor__ClientId=
#     MAW_MEDIA_UploadProcessor__ClientSecret=
#
# on the server it runs in a container that it can reach little from.  here it has all that you have, so only give it
# files you trust
ENV_FILE="/home/mmorano/maw-media/dev/media-env/upload-processor.env"
STAGES="${1:-preview,view,play,rest}"

if [ ! -f "${ENV_FILE}" ]; then
    echo "There is no ${ENV_FILE}: see the top of this script." >&2
    exit 1
fi

function load_dotenv(){
    # https://stackoverflow.com/a/66118031/134904
    source <(cat $1 | sed -e '/^#/d;/^\s*$/d' -e "s/'/'\\\''/g" -e "s/=\(.*\)/='\1'/g")
}

set -o allexport
load_dotenv "${ENV_FILE}"
MAW_MEDIA_UploadProcessor__Name="dev-${STAGES//[^a-zA-Z]/-}"
MAW_MEDIA_UploadProcessor__Stages="${STAGES}"
MAW_MEDIA_UploadProcessor__ApiUrl="https://dev-media.mikeandwan.us:8091/api/v1/"
MAW_MEDIA_UploadProcessor__Audience="https://dev-media.mikeandwan.us"
# not /tmp, which is memory.  one for each, as what is in it when one starts is deleted
MAW_MEDIA_UploadProcessor__ScratchDirectory="/var/tmp/maw-media-upload-processor/${STAGES//[^a-zA-Z]/-}"
set +o allexport

mkdir -p "${MAW_MEDIA_UploadProcessor__ScratchDirectory}"

dotnet run --project ../src/MawMedia.UploadProcessor/MawMedia.UploadProcessor.csproj
