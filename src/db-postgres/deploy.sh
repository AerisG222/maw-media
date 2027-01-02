#!/bin/bash
DBNAME="maw_media"
# the psql client.  the playbook and the test harness pass the server's own image, from
# pg_major in deploy/vars/maw-media.yml - this default is for running it by hand
IMAGE="${PG_IMAGE:-docker.io/library/postgres:19-trixie}"
PODNAME=$1
PWDFILEDIR=$2

# the scripts are all written to be re-runnable (CREATE ... IF NOT EXISTS), so a
# repeat deploy emits a NOTICE for every object that is already there.  raising
# the client threshold to warning drops that noise and leaves warnings and
# errors standing out.
#
# lock_timeout turns a stalled deploy into a failed one.  several scripts take an
# ACCESS EXCLUSIVE lock - any ALTER TABLE ... ADD COLUMN or ADD CONSTRAINT does -
# and that conflicts with the ACCESS SHARE lock every plain SELECT holds.  so one
# idle transaction or one long running query somewhere makes the deploy wait, and
# because postgres queues later lock requests behind a pending exclusive one, the
# whole run appears to stop dead on whichever script asked first rather than on
# the session actually at fault.
#
# with a timeout it fails instead, and ON_ERROR_STOP plus psql's include tracking
# then name the script and line - which is the difference between "the deploy is
# hung" and a message pointing at media.location.sql.  30s is well beyond what
# these locks need on an idle database and short enough not to read as a hang.
#
# to find the culprit when it fires:
#   SELECT pid, pg_blocking_pids(pid), state, query FROM pg_stat_activity
#   WHERE cardinality(pg_blocking_pids(pid)) > 0;
PSQL_OPTIONS="-c client_min_messages=warning -c lock_timeout=30s"

# where the sql lives from psql's point of view.  empty when psql runs on this
# host, since the scripts are then addressed relative to the working directory.
CONTEXT_PREFIX=""

# the deploy is assembled as a single psql script of \i includes and executed in
# one session, rather than one psql invocation per file.
#
# the reason is container churn.  there are ~86 scripts, and a container per
# script meant ~86 create/teardown cycles per deploy - each mounting the postgres
# image, each writing to podman's database.  podman removes a --rm container in a
# separate step after it exits, so anything that interrupts a run (a failed
# script, ctrl-c, an OOM) strands containers permanently, and `podman ps -a`
# slows down in proportion to how many have piled up.  two containers per deploy
# cannot meaningfully accumulate.
#
# ON_ERROR_STOP aborts on the first error, and psql reports the *included* file and
# line, so a failure still names the script that caused it.  no script sets session
# state - there is no session level SET and no \c anywhere in the tree - so sharing
# one session between them changes nothing.
#
# 2026-12-22 - and it is one transaction, so a deploy happens entirely or not at all.
# the scripts drop things before recreating them, and committing each on its own let
# the site see the gaps: searches failed for about two seconds of every deploy, and
# one that failed between dropping media.user_media and rebuilding
# media.user_location left every place page broken until the next good deploy.
#
# the cost is that the locks are held to the end, so a request that needs something
# being replaced waits for the deploy (about 4s) rather than failing.  it also means
# no script may BEGIN or COMMIT, or use what cannot run in a transaction - CREATE
# INDEX CONCURRENTLY, VACUUM.  CREATE DATABASE cannot either, hence run_single_script.
DRIVER=""

function showUsage() {
    echo "deploy.sh <podname> <pwddir>"
}

function header() {
    DRIVER+="\\echo ''"$'\n'
    DRIVER+="\\echo '** ${1} **'"$'\n'
}

function queue() {
    DRIVER+="\\echo '    - ${1}'"$'\n'
    DRIVER+="\\i ${CONTEXT_PREFIX}${1}"$'\n'
}

# runs whatever has been queued so far, in one psql session and one transaction, and
# aborts the deploy if any of it fails.  psql exits at the first error without
# reaching the COMMIT, so postgres rolls the whole of it back.
function run_driver() {
    local status=0

    printf 'BEGIN;\n%s\nCOMMIT;\n' "${DRIVER}" | psql_run "${DBNAME}"
    status=$?

    DRIVER=""

    if [ ${status} -ne 0 ]
    then
        echo "" >&2
        echo "** DEPLOY FAILED (exit ${status}) - nothing was changed, see the psql error above for the script and line **" >&2
        exit 1
    fi
}

# one script, on its own, for the case where a non-zero exit is expected.
# CREATE DATABASE has no IF NOT EXISTS, so it fails on every run after the first.
function run_single_script() {
    local script=$1
    local db=$2

    echo "    - ${script}"

    printf '%s' "\\i ${CONTEXT_PREFIX}${script}"$'\n' | psql_run "${db}"

    return 0
}

# reads the script to run from stdin.  -i on podman run is load bearing: without
# it the container gets no stdin and psql silently does nothing.  so is --restart no,
# here and in postgres_is_ready: on the deployed pod a container that joins it inherits
# the pod's restart policy (always), even with --rm, and would be restarted every time
# it exits
function psql_run() {
    local db=$1

    if [ "${PODNAME}" == "" ]
    then
        PGOPTIONS="${PSQL_OPTIONS}" psql \
            -d "${db}" \
            -q \
            -v ON_ERROR_STOP=1
    else
        podman run --rm -i \
            --restart no \
            --pod "${PODNAME}" \
            --env "POSTGRES_PASSWORD_FILE=/secrets/psql-postgres" \
            --env "PGOPTIONS=${PSQL_OPTIONS}" \
            --volume "${PWDFILEDIR}":/secrets:ro \
            --volume "$(pwd)":/tmp/context:ro \
            --security-opt label=disable \
            "${IMAGE}" \
                psql \
                    -h 127.0.0.1 \
                    -U postgres \
                    -d "${db}" \
                    -q \
                    -v ON_ERROR_STOP=1
    fi
}

# postgres may still be starting when a deploy begins - the integration test
# harness starts a container and deploys straight after a short sleep.  the very
# first script would then fail to connect, and since any failure now aborts the
# run, a startup race would read as a broken deploy.
function wait_for_postgres() {
    local attempts=60
    local i=1

    while [ ${i} -le ${attempts} ]
    do
        if postgres_is_ready
        then
            return 0
        fi

        sleep 1
        i=$((i + 1))
    done

    echo "" >&2
    echo "** DEPLOY FAILED: postgres was not reachable after ${attempts} attempts **" >&2
    exit 1
}

function postgres_is_ready() {
    if [ "${PODNAME}" == "" ]
    then
        psql -d postgres -q -c "SELECT 1" > /dev/null 2>&1
    else
        podman run --rm \
            --restart no \
            --pod "${PODNAME}" \
            --env "POSTGRES_PASSWORD_FILE=/secrets/psql-postgres" \
            --volume "${PWDFILEDIR}":/secrets:ro \
            --security-opt label=disable \
            "${IMAGE}" \
                psql \
                    -h 127.0.0.1 \
                    -U postgres \
                    -d postgres \
                    -q \
                    -c "SELECT 1" > /dev/null 2>&1
    fi
}

function main() {
    if [ "${PODNAME}" != "" ]
    then
        CONTEXT_PREFIX="/tmp/context/"
    fi

    wait_for_postgres

    # header "pull latest postgres image"
    # podman pull "${IMAGE}"

    echo ""
    echo "** database ${DBNAME} **"
    run_single_script "database/maw_media.sql" "postgres" &> /dev/null

    header "full text search"
    queue "full-text-search/extension-dict_xsyn.sql"
    queue "full-text-search/dictionary-xsyn.sql"
    queue "full-text-search/dictionary-english_hunspell.sql"
    queue "full-text-search/dictionary-english.sql"

    header "roles"
    queue "roles/maw_media.sql"

    header "users"
    queue "users/svc_maw_media.sql"

    header "schemas"
    queue "schemas/media.sql"

    header "tables"
    queue "tables/media.scale.sql"
    queue "tables/media.place_kind.sql"
    queue "tables/media.place.sql"
    queue "tables/media.place_alias.sql"
    queue "tables/media.location.sql"
    queue "tables/media.point_of_interest.sql"
    queue "tables/media.type.sql"
    queue "tables/media.user.sql"
    queue "tables/media.group.sql"
    queue "tables/media.external_identity.sql"
    queue "tables/media.user_group.sql"
    queue "tables/media.permission.sql"
    queue "tables/media.role.sql"
    queue "tables/media.role_permission.sql"
    queue "tables/media.user_role.sql"
    queue "tables/media.audit_event.sql"
    queue "tables/media.sign_in_token.sql"
    queue "tables/media.invitation.sql"
    queue "tables/media.category.sql"
    queue "tables/media.category_favorite.sql"
    queue "tables/media.media.sql"
    queue "tables/media.category_media.sql"
    queue "tables/media.category_submission.sql"
    queue "tables/media.upload.sql"
    queue "tables/media.processing_task.sql"
    queue "tables/media.processor.sql"
    queue "tables/media.place_2.sql"
    queue "tables/media.file.sql"
    queue "tables/media.category_group.sql"
    queue "tables/media.share_request.sql"
    queue "tables/media.share_link.sql"
    queue "tables/media.share_link_join.sql"
    queue "tables/media.media_group.sql"
    queue "tables/media.comment.sql"
    queue "tables/media.favorite.sql"
    queue "tables/media.person_status.sql"
    queue "tables/media.person.sql"
    queue "tables/media.person_favorite.sql"
    queue "tables/media.clan.sql"
    queue "tables/media.clan_person.sql"
    queue "tables/media.face.sql"
    queue "tables/media.landmark.sql"
    queue "tables/media.landmark_class.sql"
    queue "tables/media.landmark_landmark_class.sql"
    queue "tables/media.landmark_hidden_class.sql"
    queue "tables/media.landmark_gone_class.sql"
    queue "tables/media.landmark_cell.sql"
    queue "tables/media.landmark_cell_landmark.sql"

    header "views"
    queue "views/media.category_search.sql"
    queue "views/media.file_detail.sql"
    queue "views/media.media_detail.sql"
    queue "views/media.media_exif_gps.sql"
    queue "views/media.media_gps.sql"
    queue "views/media.media_inaccurate_location.sql"
    queue "views/media.media_location.sql"
    queue "views/media.user_category.sql"
    queue "views/media.user_media.sql"
    queue "views/media.user_face.sql"
    queue "views/media.user_located_media.sql"
    queue "views/media.user_location.sql"
    queue "views/media.landmark_class_hidden.sql"
    queue "views/media.landmark_class_gone.sql"
    queue "views/media.landmark_shown.sql"

    header "seed"
    queue "seed/media.type.sql"
    queue "seed/media.scale.sql"
    queue "seed/media.place_kind.sql"
    queue "seed/media.landmark_hidden_class.sql"
    queue "seed/media.landmark_gone_class.sql"
    queue "seed/media.permission.sql"
    queue "seed/media.role.sql"

    header "functions"
    # sql rather than plpgsql, so checked when it is made: before what is written in sql too
    queue "funcs/media.get_is_private.sql"
    queue "funcs/media.accept_invitation.sql"
    queue "funcs/media.add_category_media.sql"
    queue "funcs/media.add_comment.sql"
    queue "funcs/media.add_group_member.sql"
    queue "funcs/media.approve_category_media.sql"
    queue "funcs/media.assign_all_location_places.sql"
    queue "funcs/media.approve_sign_in.sql"
    queue "funcs/media.assign_location_place.sql"
    queue "funcs/media.attach_sign_in.sql"
    queue "funcs/media.build_media_slug.sql"
    queue "funcs/media.build_place_slug.sql"
    queue "funcs/media.bulk_clear_media_gps_override.sql"
    queue "funcs/media.can_approve_media.sql"
    queue "funcs/media.can_change_category.sql"
    queue "funcs/media.can_manage_user.sql"
    queue "funcs/media.can_see_unpublished_media.sql"
    queue "funcs/media.claim_processing_task.sql"
    queue "funcs/media.cancel_share_request.sql"
    queue "funcs/media.check_user_groups.sql"
    queue "funcs/media.check_user_roles.sql"
    queue "funcs/media.clear_media_gps_override.sql"
    queue "funcs/media.clear_media_groups.sql"
    queue "funcs/media.clear_place_cover.sql"
    queue "funcs/media.bulk_set_media_gps_override.sql"
    queue "funcs/media.build_search_query.sql"
    queue "funcs/media.close_group_invitations.sql"
    queue "funcs/media.complete_processing_task.sql"
    queue "funcs/media.confirm_sign_in.sql"
    queue "funcs/media.create_category.sql"
    queue "funcs/media.create_clan.sql"
    queue "funcs/media.create_external_identity.sql"
    queue "funcs/media.create_group.sql"
    queue "funcs/media.create_invitation.sql"
    queue "funcs/media.create_own_group.sql"
    queue "funcs/media.create_role.sql"
    queue "funcs/media.create_share_link.sql"
    queue "funcs/media.create_sign_in_code.sql"
    queue "funcs/media.create_sign_in_link.sql"
    queue "funcs/media.create_upload.sql"
    queue "funcs/media.create_user.sql"
    queue "funcs/media.decline_category_media.sql"
    queue "funcs/media.decide_share_request.sql"
    queue "funcs/media.delete_abandoned_uploads.sql"
    queue "funcs/media.delete_clan.sql"
    queue "funcs/media.delete_faces.sql"
    queue "funcs/media.delete_group.sql"
    queue "funcs/media.delete_own_group.sql"
    queue "funcs/media.delete_persons.sql"
    queue "funcs/media.delete_role.sql"
    queue "funcs/media.delete_upload.sql"
    queue "funcs/media.describe_groups.sql"
    queue "funcs/media.describe_role.sql"
    queue "funcs/media.describe_roles.sql"
    queue "funcs/media.ensure_category_teaser.sql"
    queue "funcs/media.ensure_personal_group.sql"
    queue "funcs/media.fail_processing_task.sql"
    queue "funcs/media.favorite_category.sql"
    queue "funcs/media.favorite_media.sql"
    queue "funcs/media.favorite_person.sql"
    queue "funcs/media.find_category_slug.sql"
    queue "funcs/media.finish_upload.sql"
    queue "funcs/media.get_add_media_mode.sql"
    queue "funcs/media.get_approval_room.sql"
    queue "funcs/media.bearing_degrees.sql"
    queue "funcs/media.distance_meters.sql"
    queue "funcs/media.fix_inaccurate_location.sql"
    queue "funcs/media.get_admin_group_id.sql"
    queue "funcs/media.get_admin_summary.sql"
    queue "funcs/media.get_audit_events.sql"
    queue "funcs/media.get_can_share.sql"
    queue "funcs/media.get_can_invite.sql"
    queue "funcs/media.get_invitations.sql"
    queue "funcs/media.get_inviters.sql"
    queue "funcs/media.get_open_invitation.sql"
    queue "funcs/media.get_open_processing_claims.sql"
    queue "funcs/media.get_categories.sql"
    queue "funcs/media.get_categories_without_gps.sql"
    queue "funcs/media.get_category_groups.sql"
    queue "funcs/media.get_category_media.sql"
    queue "funcs/media.get_category_people.sql"
    queue "funcs/media.get_category_sharing.sql"
    queue "funcs/media.get_category_years.sql"
    queue "funcs/media.get_changeable_media.sql"
    queue "funcs/media.get_clans.sql"
    queue "funcs/media.get_comments.sql"
    queue "funcs/media.get_face_exists.sql"
    queue "funcs/media.get_gps_override_review.sql"
    queue "funcs/media.get_group_members.sql"
    queue "funcs/media.get_groups.sql"
    queue "funcs/media.get_inaccurate_locations.sql"
    queue "funcs/media.get_is_admin.sql"
    # in sql rather than plpgsql, so what they call has to be there
    queue "funcs/media.find_uploads.sql"
    queue "funcs/media.get_share_link_state.sql"
    queue "funcs/media.get_is_draft.sql"
    queue "funcs/media.get_landmark_cells_to_lookup.sql"
    queue "funcs/media.get_landmark_classes.sql"
    queue "funcs/media.get_landmark_classes_to_fetch.sql"
    queue "funcs/media.get_permissions.sql"
    queue "funcs/media.get_people.sql"
    queue "funcs/media.get_category_owners.sql"
    queue "funcs/media.get_roles.sql"
    queue "funcs/media.get_own_sign_ins.sql"
    queue "funcs/media.get_own_groups.sql"
    queue "funcs/media.get_sign_in_token.sql"
    queue "funcs/media.get_sign_ins.sql"
    queue "funcs/media.get_site_groups.sql"
    queue "funcs/media.get_users.sql"
    queue "funcs/media.landmark_existed.sql"
    queue "funcs/media.landmark_payload.sql"
    # a view, but it calls distance_meters, bearing_degrees and landmark_existed,
    # so it is created after them rather than with the other views
    queue "views/media.media_landmark.sql"
    queue "funcs/media.get_landmark_title.sql"
    queue "funcs/media.get_media_landmarks.sql"
    queue "funcs/media.get_locations_without_metadata.sql"
    queue "funcs/media.get_managed_categories.sql"
    queue "funcs/media.get_media.sql"
    queue "funcs/media.get_media_faces.sql"
    queue "funcs/media.get_media_file.sql"
    queue "funcs/media.get_media_gps.sql"
    queue "funcs/media.get_media_groups.sql"
    queue "funcs/media.get_media_places.sql"
    queue "funcs/media.get_metadata.sql"
    queue "funcs/media.get_person_categories.sql"
    queue "funcs/media.get_person_media.sql"
    queue "funcs/media.get_persons.sql"
    queue "funcs/media.get_place_ancestors.sql"
    queue "funcs/media.get_place_categories.sql"
    queue "funcs/media.get_place_cover_candidate.sql"
    queue "funcs/media.get_place_descendants.sql"
    queue "funcs/media.get_place_media.sql"
    queue "funcs/media.get_places.sql"
    queue "funcs/media.get_processing_claim.sql"
    # a view, but it calls get_is_draft and get_admin_group_id, and the next one reads it
    queue "views/media.upload_to_archive.sql"
    queue "funcs/media.get_processing_status.sql"
    queue "funcs/media.get_random_media.sql"
    queue "funcs/media.get_restricted_media.sql"
    queue "funcs/media.get_scales.sql"
    queue "funcs/media.get_share_link_access.sql"
    queue "funcs/media.get_share_link_can_join.sql"
    queue "funcs/media.get_share_link_people.sql"
    queue "funcs/media.get_share_links.sql"

    # not with the other views, as it asks media.get_share_link_state
    queue "views/media.link_media.sql"
    queue "funcs/media.get_link_category.sql"
    queue "funcs/media.get_link_file.sql"
    queue "funcs/media.get_link_media.sql"
    queue "funcs/media.get_share_requests.sql"
    queue "funcs/media.get_stats.sql"
    queue "funcs/media.get_stats_for_year.sql"
    queue "funcs/media.get_submissions.sql"
    queue "funcs/media.get_unchecked_uploads.sql"
    queue "funcs/media.get_unfiled_media.sql"
    queue "funcs/media.get_upload_allowance.sql"
    queue "funcs/media.get_uploads.sql"
    queue "funcs/media.get_uploads_to_archive.sql"
    queue "funcs/media.get_user_can_view_face.sql"
    queue "funcs/media.get_user_permissions.sql"
    queue "funcs/media.get_user_state.sql"
    queue "funcs/media.get_visible_person_count.sql"
    queue "funcs/media.has_permission.sql"
    queue "funcs/media.join_share_link.sql"
    queue "funcs/media.let_in.sql"
    queue "funcs/media.mark_access_changed.sql"
    queue "funcs/media.merge_places.sql"
    queue "funcs/media.move_category_media.sql"
    queue "funcs/media.normalize_place_name.sql"
    queue "funcs/media.note_processor.sql"
    queue "funcs/media.open_share_link.sql"
    queue "funcs/media.publish_media.sql"
    queue "funcs/media.refresh_category_search.sql"
    queue "funcs/media.reject_sign_in.sql"
    queue "funcs/media.remove_category_media.sql"
    queue "funcs/media.remove_group_member.sql"
    queue "funcs/media.remove_own_sign_in.sql"
    queue "funcs/media.remove_sign_in.sql"
    queue "funcs/media.remove_user_sign_in.sql"
    queue "funcs/media.renew_processing_claim.sql"
    queue "funcs/media.request_category_share.sql"
    queue "funcs/media.reserve_media.sql"
    queue "funcs/media.reserve_uploads.sql"
    queue "funcs/media.resolve_place.sql"
    queue "funcs/media.retry_processing_tasks.sql"
    queue "funcs/media.revoke_invitation.sql"
    queue "funcs/media.revoke_share_link.sql"
    queue "funcs/media.search_categories.sql"
    queue "funcs/media.set_category_contribute.sql"
    queue "funcs/media.set_category_groups.sql"
    queue "funcs/media.set_category_hide_locations.sql"
    queue "funcs/media.set_category_owner.sql"
    queue "funcs/media.set_category_person.sql"
    queue "funcs/media.set_category_teaser.sql"
    queue "funcs/media.set_clan_persons.sql"
    queue "funcs/media.set_landmark_cell_failure.sql"
    queue "funcs/media.set_landmark_cell_result.sql"
    queue "funcs/media.set_landmark_class_hidden.sql"
    queue "funcs/media.set_landmark_classes.sql"
    queue "funcs/media.set_location_metadata.sql"
    queue "funcs/media.set_media_gps_override.sql"
    queue "funcs/media.set_media_groups.sql"
    queue "funcs/media.set_place_cover.sql"
    queue "funcs/media.set_place_parent.sql"
    queue "funcs/media.set_point_of_interest.sql"
    queue "funcs/media.set_media_archived.sql"
    queue "funcs/media.set_upload_progress.sql"
    queue "funcs/media.set_user_disabled.sql"
    queue "funcs/media.set_user_groups.sql"
    queue "funcs/media.set_user_roles.sql"
    queue "funcs/media.strip_locations.sql"
    queue "funcs/media.sync_faces.sql"
    queue "funcs/media.sync_person_statuses.sql"
    queue "funcs/media.sync_persons.sql"
    queue "funcs/media.update_category.sql"
    queue "funcs/media.update_clan.sql"
    queue "funcs/media.update_group.sql"
    queue "funcs/media.update_own_group.sql"
    queue "funcs/media.update_role.sql"
    queue "funcs/media.update_share_link.sql"
    queue "funcs/media.use_sign_in_token.sql"

    header "post-deploy"
    queue "post-deploy/media.assign_all_location_places.sql"

    run_driver

    echo ""
    echo "** completed ${DBNAME} **"
}

if [ "${PODNAME}" = "" ]; then
    showUsage
    exit
fi

if [ "${PWDFILEDIR}" = "" ]; then
    showUsage
    exit
fi

main
