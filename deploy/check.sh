#!/bin/bash
# checks the playbooks and templates without deploying anything: no target host, no
# password and no secret is needed.  run it after changing anything in deploy/.
#
# the templates are rendered for real first, because the linters do not: an error in one
# otherwise only shows part way through a deploy.  (bash's length expansion in logs.sh
# did exactly that - its brace-hash opens a comment in jinja.)
#
# every check runs even when an earlier one fails, and the exit status is 1 if any did.
set -uo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")" || exit 1

if [ ! -d '.venv' ]; then
    echo 'Please run ./prepare-control-env.sh first!' >&2
    exit 1
fi

source .venv/bin/activate

out=$(mktemp -d)
trap 'rm -rf "${out}"' EXIT

failed=()

# check <name> <command...> - quiet unless it fails, or has warnings to show
check() {
    local name=$1
    local log="${out}/check.log"
    shift

    if "$@" > "${log}" 2>&1; then
        echo "ok      ${name}"
        grep -E '\(warning\)' "${log}" | sed 's/^/          /'
    else
        echo "FAILED  ${name}"
        # without the templates that rendered fine
        grep -v '^changed: ' "${log}" | sed 's/^/          /'
        failed+=("${name}")
    fi
}

mkdir "${out}/rendered"

check "render templates" \
    ansible-playbook --inventory localhost, --extra-vars "check_dir=${out}/rendered" check-playbook.yml

for f in deploy.sh prepare-control-env.sh check.sh files/*.sh "${out}"/rendered/*.sh; do
    [ -e "${f}" ] && check "bash syntax: ${f#"${out}"/}" bash -n "${f}"
done

if [ -e "${out}/rendered/kube.yml" ]; then
    check "yaml: rendered/kube.yml" \
        python -c 'import sys, yaml; list(yaml.safe_load_all(open(sys.argv[1])))' "${out}/rendered/kube.yml"
fi

# the jobs' units name the pod's, which quadlet generates on the target - an empty
# stand-in lets systemd find it.  one call for all of them, so a timer finds its service
units=("${out}"/rendered/*.service "${out}"/rendered/*.timer)

if [ -e "${units[0]}" ]; then
    pod=$(sed -nE 's/^pod:[[:space:]]*([^[:space:]]+).*/\1/p' vars/maw-media.yml)
    printf '[Service]\nType=oneshot\nExecStart=/bin/true\n' > "${out}/rendered/${pod}.service"

    # the trailing colon keeps systemd's own directories, for timers.target and the like.
    # recursive-errors=no: report on these units, not on whatever else they pull in.
    # a runtime dir of its own, as --user needs one and only a login session has it
    mkdir -m 700 "${out}/runtime"
    check "systemd units" \
        env XDG_RUNTIME_DIR="${out}/runtime" SYSTEMD_UNIT_PATH="${out}/rendered:" systemd-analyze --user --man=no --recursive-errors=no verify "${units[@]}"
fi

for p in maw-media-playbook.yml pg-upgrade-playbook.yml; do
    check "syntax: ${p}" \
        ansible-playbook --syntax-check --inventory inventories/staging.yml --extra-vars mawenv=staging "${p}"
done

check "ansible-lint" \
    ansible-lint --offline --nocolor -p maw-media-playbook.yml pg-upgrade-playbook.yml check-playbook.yml

echo ""

if [ ${#failed[@]} -gt 0 ]; then
    echo "${#failed[@]} failed: $(IFS=,; echo "${failed[*]}" | sed 's/,/, /g')"
    exit 1
fi

echo "all checks passed"
