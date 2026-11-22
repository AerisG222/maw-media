#!/bin/bash
get_value() {
    local prompt=$1
    local secure=$2
    local default=$3
    local val=

    while [ "${val}" = "" ]
    do
        if [ "${secure}" = "y" ]; then
            read -e -r -s -p "${prompt}" val
        else
            read -e -r -p "${prompt}" val
        fi

        if [ "${val}" = "" -a "${default}" != "" ]; then
            val="${default}"
        fi
    done

    echo "${val}"
}

get_file() {
    local prompt=$1
    local file=$2

    while [ "${file}" = "" -o ! -f "${file}" ]
    do
        file=$(get_value "${prompt}" 'n')
    done

    echo "${file}"
}

# the environments to offer, e.g. get_maw_env staging prod
get_maw_env() {
    local env=
    local allowed=" $* "

    while [ "${env}" = "" ]
    do
        env=$(get_value "Enter deployment environment [${*// / | }]: " 'n')

        if [[ "${allowed}" != *" ${env} "* ]]; then
            env=
        fi
    done

    echo "${env}"
}

get_action() {
    local action=

    while [ "${action}" = "" ]
    do
        action=$(get_value 'What would you like to do? [deploy | pg-upgrade] (deploy): ' 'n' 'deploy')

        if [ "${action}" != "deploy" -a "${action}" != "pg-upgrade" ]; then
            action=
        fi
    done

    echo "${action}"
}

get_deploy_target() {
    local target=

    while [ "${target}" = "" ]
    do
        target=$(get_value 'Enter what to deploy [app | db | both]: ' 'n' 'app')

        if [ "${target}" != "app" -a "${target}" != "db" -a "${target}" != "both" ]; then
            target=
        fi
    done

    echo "${target}"
}

# one place where the playbook is invoked, so the inventory, the password file
# and the vars file are named once rather than per caller.
#
# the schema deploy is the same playbook with --tags db - see the tagging note in
# maw-media-playbook.yml for why it is opt in - so the only thing that varies
# here is whether that tag is passed.
run_playbook() {
    local playbook=$1
    local tags=$2
    local -a tag_args=()

    if [ "${tags}" != "" ]; then
        tag_args=(--tags "${tags}")
    fi

    # the next line may be needed if sshkeys are not configured on target
    #--connection-password-file ~/maw-www/staging/ansible/connection-password-file \

    ansible-playbook \
        --become-password-file "~/maw-media/${MAW_ENV}/ansible/become-password-file" \
        --inventory "inventories/${MAW_ENV}.yml" \
        --extra-vars "@~/maw-media/${MAW_ENV}/ansible/vars.yml" \
        --extra-vars "mawenv=${MAW_ENV}" \
        "${tag_args[@]}" \
        "${playbook}"
}

# deploy.sh            deploy the api and/or the schema
# deploy.sh pg-upgrade carry the postgres data forward to the pg_major in vars/maw-media.yml,
#                      then deploy on it.  dev is offered too, for the local dev pod
# deploy.sh            with no argument, asks which
ACTION="${1:-$(get_action)}"

case "${ACTION}" in
    deploy|pg-upgrade)
        ;;
    *)
        echo "usage: deploy.sh [deploy | pg-upgrade]"
        exit 1
        ;;
esac

if [ ! -d '.venv' ]; then
    echo 'Please run the prepare script first first!'
    exit
else
    source .venv/bin/activate
fi

if [ "${ACTION}" = "pg-upgrade" ]; then
    MAW_ENV=$(get_maw_env dev staging prod)
    PG_MAJOR=$(sed -nE 's/^pg_major:[[:space:]]*([0-9]+).*/\1/p' vars/maw-media.yml)
    CONFIRM=$(get_value "Upgrade ${MAW_ENV} to postgres ${PG_MAJOR}?  The database is down for a few minutes [y/N]: " 'n' 'n')

    if [ "${CONFIRM}" != "y" ]; then
        echo 'Cancelled'
        exit
    fi

    # dev is the local pod tools/db-dev-start.py creates: it runs as you, with no become
    # password or secrets, and its settings are in the repo (vars/dev.yml)
    if [ "${MAW_ENV}" = "dev" ]; then
        exec ansible-playbook \
            --inventory inventories/dev.yml \
            --extra-vars @vars/dev.yml \
            pg-upgrade-playbook.yml
    fi

    # ends with an application deploy on the new postgres.  the schema is not redeployed -
    # the restore carried it over as it was
    run_playbook pg-upgrade-playbook.yml ""
    exit
fi

MAW_ENV=$(get_maw_env staging prod)
DEPLOY_TARGET=$(get_deploy_target)

if [ "${DEPLOY_TARGET}" = "db" -o "${DEPLOY_TARGET}" = "both" ]; then
    echo ""
    echo "** deploying database schema to ${MAW_ENV} **"

    if ! run_playbook maw-media-playbook.yml "db"; then
        echo "" >&2
        echo "** DATABASE DEPLOY FAILED - the application was not deployed **" >&2
        echo "** a pre-deploy dump is in ~/maw-media/pg-predeploy on the target **" >&2
        exit 1
    fi
fi

# the schema goes first when both are asked for, so the api never starts against
# a schema older than the code that expects it
if [ "${DEPLOY_TARGET}" = "app" -o "${DEPLOY_TARGET}" = "both" ]; then
    echo ""
    echo "** deploying application to ${MAW_ENV} **"

    run_playbook maw-media-playbook.yml ""
fi
