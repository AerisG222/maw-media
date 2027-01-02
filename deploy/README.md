# Notes for Deployment

To deploy the application, an ansible playbook is provided to easily deploy this site to
one or more nodes. It makes a couple of key assumptions:

1. Remote OS is Linux and has SSH running that can be accessed from the machine where the scripts run.
2. This playbook only focuses on getting this application running in a podman pod, and is expected that a different deployment will be made to serve as the reverse proxy (i.e. maw-gateway).
3. Trying to keep this simple for now - I went crazy building out an advanced playbook last time, but there are so many steps and I don't need to run often, so I rather not run it and don't want to revamp it for the new solution.
4. Once deployed, you currently will still need to run the following steps manually:
    1. run the apply-migration step to load data from legacy database (/tools/legacy_db_migration)
    2. set the password for the svc_maw_media db role

## Checking Before a Deploy

`./check.sh` checks everything here without deploying: it needs the `.venv` (see Control Node Setup) but no
target, password or secret, and takes a few seconds. Run it after changing anything in `deploy/`.

It renders every template with ansible, using the stand-in values in `vars/check.yml`, then checks what came
out: `bash -n` for the scripts, `systemd-analyze verify` for the units, and that `kube.yml` is valid yaml. The
playbooks get a syntax check and `ansible-lint` (rules in `.ansible-lint`).

It does not read the real `~/maw-media/<env>/ansible/vars.yml`, so it can not tell that an environment is
missing a variable.

## Deploying the Database Schema

The schema lives in `src/db-postgres/` and is deployed by the same playbook,
driven by the same script. `./deploy.sh` asks two questions:

```
Enter deployment environment [staging | prod]:
Enter what to deploy [app | db | both]:
```

| answer | what runs |
| ------ | --------- |
| `app`  | the application only - never touches the database (the default, and what this script always did before) |
| `db`   | the schema only, via `--tags db` |
| `both` | the schema first, then the application |

The schema deploy stages `src/db-postgres/` onto the target and runs its
`deploy.sh` there against the pod, so there is no longer any need to copy the
directory by hand.

`both` runs the schema first deliberately, so the api never starts against a
schema older than the code that expects it. If the schema deploy fails, the
application deploy does not run.

### Why it is opt-in rather than part of every run

The schema scripts are all re-runnable, but running them is neither free nor
silent, and none of it belongs in a routine container image bump:

* `views/media.category_search.sql` drops and rebuilds a materialized view over
  the whole library
* `views/media.user_media.sql` does a `DROP VIEW ... CASCADE` that takes
  `user_face` and `user_location` with it
* `post-deploy/media.assign_all_location_places.sql` walks every geocoded
  location
* every `ALTER TABLE` takes an `ACCESS EXCLUSIVE` lock, which ordinary reads
  block on - `deploy.sh` sets `lock_timeout=30s`, so a blocked deploy fails
  rather than hangs

It all runs in one transaction. While it does (a few seconds), requests that need
something being replaced wait for it, and if any script fails the whole deploy is
rolled back, leaving the schema as it was.

### Pre-deploy dumps

A `pg_dump -Fc` is taken immediately before the schema deploy and written to
`~/maw-media/pg-predeploy/` on the target, named
`maw_media.predeploy.<timestamp>.dump`. The five most recent are kept.

This is deliberately **not** `pg-backups/`: the nightly rclone job runs
`sync /backups`, so a dump left there would be uploaded to Drive, and then
deleted from Drive again as soon as it was pruned locally. These are local undo
buttons for a deploy that went wrong; `pg-backups/` is the archive.

To roll back, restore the dump taken just before the deploy:

```
~/maw-media/scripts/logs.sh pod               # confirm what went wrong first
podman exec -i pod-maw-media-maw-media-postgres \
    pg_restore -h localhost -U postgres -d maw_media --clean --if-exists \
    < ~/maw-media/pg-predeploy/maw_media.predeploy.<timestamp>.dump
```

## Background jobs

The jobs in `src/MawMedia.Jobs` run from their own image, `maw-media-jobs`, built
by the same workflow as the api. Each is a one shot container in the api's pod
(for postgres), started by a systemd user timer:

| timer | runs | where |
| ----- | ---- | ----- |
| `maw-media-location-correction.timer` | every 15 minutes | everywhere |
| `maw-media-reverse-geocode.timer` | daily, 02:12 | everywhere |
| `maw-media-archive-uploads.timer` | every 15 minutes | where there is an aws key - prod, see below |
| `maw-media-landmarks.timer` | hourly | where `landmarks_enabled` (vars/maw-media.yml) is true - prod |

A deploy leaves each timer as the table says. Between deploys:

```
systemctl --user stop maw-media-landmarks.timer        # pause
systemctl --user start maw-media-landmarks.service     # run a pass now
~/maw-media/scripts/logs.sh landmarks                  # its log
```

`~/maw-media/scripts/logs.sh` shows one part's log, newest first: `api` (the
default), `db`, `pod` (both, with the pod's start and stop), `archive-uploads`, `landmarks`,
`location-correction`, `reverse-geocode`, `upload-processor-quick`, `upload-processor-heavy`,
`pg-maintenance`, `rclone`, or the groups `jobs`, `upload-processors` and `all`. Anything after the name goes to journalctl - `-f` to
follow, `--since today`, `-p warning`.

`~/maw-media/scripts/clean-face-images.sh` lists the face crops whose face is no
longer in the database; `--delete` removes them. Worth one run after the first
deploy that has it, for those left from before the api removed them itself.

They read the database password from their own copy of the passfile in
`jobs-secrets/` - see `dir_jobssecrets` for why it is not shared with the api.
The reverse-geocode job's google key (`revgeo_google_api_key`) is written to
`jobs-env/reverse-geocode.env` and passed with `--env-file`.

Reverse geocoding used to be the separate ReverseGeocode tool, which worked
through the api with its own Auth0 client. A deploy removes its old
`reverse-geocode` unit, timer and secrets, and of the `revgeo_*` vars only
`revgeo_google_api_key` is still read.

## Second copies of uploads

`maw-media-archive-uploads.timer` sends the original of what people upload to S3 Deep Archive, once it is published
(`src/MawMedia.Jobs.ArchiveUploads`, `docs/content-management.md` section 5.3). They go to `uploads/` in the bucket the
publisher uses, which has its own by year. The job can only add to that folder, never read, replace or delete, so a
stolen key can not touch what is there. It is installed everywhere, and runs where there is a key and a bucket.

**Only production has a bucket**, so nothing is sent from dev or staging, even if they were given the key. To test
there, make another bucket, and a key for only that:

- staging: set `archive_aws_test_bucket` in its `vars.yml`, and the three settings of step 5 below
- dev: `tools/jobs-dev-run.sh archive-uploads` says what to put in the env file. It asks for the name of the bucket
  before it sends anything, and refuses production's

To turn it on in production:

1. **Make the key.** In AWS, IAM, Users, create `maw-media-archive` without access to the console. Under Permissions,
   "Create inline policy", JSON:

   ```json
   {
       "Version": "2012-10-17",
       "Statement": [
           {
               "Sid": "AddUploads",
               "Effect": "Allow",
               "Action": ["s3:PutObject", "s3:AbortMultipartUpload"],
               "Resource": "arn:aws:s3:::mikeandwan-us-assets/uploads/*"
           }
       ]
   }
   ```

   Then under Security credentials, "Create access key", for an application outside AWS.
2. **Refuse to overwrite.** In S3, the bucket, Permissions, "Bucket policy". If there is one already, add only what is
   in `Statement` to it:

   ```json
   {
       "Version": "2012-10-17",
       "Statement": [
           {
               "Sid": "NeverReplaceUploads",
               "Effect": "Deny",
               "Principal": "*",
               "Action": "s3:PutObject",
               "Resource": "arn:aws:s3:::mikeandwan-us-assets/uploads/*",
               "Condition": {
                   "Null": { "s3:if-none-match": "true" },
                   "Bool": { "s3:ObjectCreationOperation": "true" }
               }
           }
       ]
   }
   ```

   The second condition leaves out the steps of sending a large file in parts, which can not say it. The last of
   them, which makes the file, can, and has to.
3. **Clear away what was cut short.** In the bucket, Management, create a lifecycle rule for the prefix `uploads/` with
   only "Delete expired object delete markers or incomplete multipart uploads", incomplete uploads after 7 days. Parts
   of a file that never arrived whole are otherwise paid for and not shown.
4. **Try it**, with the new key. The first has to work, and the second and third have to be refused, with
   `PreconditionFailed` and `AccessDenied`. The little file stays, as this key can not delete it:

   ```
   read -rp 'key id: ' AWS_ACCESS_KEY_ID; read -rsp 'secret: ' AWS_SECRET_ACCESS_KEY; export AWS_ACCESS_KEY_ID AWS_SECRET_ACCESS_KEY
   echo test > /tmp/archive-test.txt
   put() { aws s3api put-object --region <region> --bucket mikeandwan-us-assets --key uploads/test.txt --body /tmp/archive-test.txt "$@"; }
   put --if-none-match '*'
   put --if-none-match '*'
   put
   unset AWS_ACCESS_KEY_ID AWS_SECRET_ACCESS_KEY
   ```
5. put `archive_aws_region` (the bucket's), `archive_aws_access_key_id` and `archive_aws_secret_access_key` in
   `~/maw-media/prod/ansible/vars.yml`, and deploy

Admin, Processing shows how many are not in AWS yet, and warns when one has waited for a day.

**Getting something back**: the database says where each is, by the name it was sent with, or by the id of the photo
or video. That goes for the library's too, but for those published before 2027, which were not noted:

```sql
SELECT m.id, m.archive_key, m.archived, c.year, c.name AS category, u.name AS sent_by
FROM media.media m
LEFT JOIN media.category_media cm ON cm.media_id = m.id
LEFT JOIN media.category c ON c.id = cm.category_id
LEFT JOIN media.upload up ON up.media_id = m.id
LEFT JOIN media.user u ON u.id = up.user_id
WHERE m.archive_key ILIKE '%dsc_1234%';
```

It has to be restored first, in the S3 console or with `aws s3api restore-object`, which takes up to two days. Use an
account of your own, as the key can not.

## Upload processors

Two containers make what the site shows from what people upload (`src/MawMedia.UploadProcessor`,
`docs/content-management.md` section 5.2). They are the same image, always running, and ask the api for work through
the gateway. There are two as each takes one file at a time, and a long video would hold up everybody's thumbnails.

| unit | makes | memory, at most |
| ---- | ----- | --------------- |
| `maw-media-upload-processor-quick` | thumbnails, and photos up to full hd | 2 GB |
| `maw-media-upload-processor-heavy` | videos, and everything larger | 16 GB, and only while at a 4K video does it need most of that |

The site and the database go first when the cores are busy (`--cpu-shares`).

They are installed everywhere, and run where they can sign in. To turn them on in an environment:

1. in Auth0, add the permission to that environment's api, named like the others there, with the api's identifier in
   front: `https://media.mikeandwan.us/media:process` for production, `https://dev-media.mikeandwan.us/media:process` for
   dev. Then make a "Machine to Machine" application, and give it that permission and no other
2. put its id and secret in `~/maw-media/<env>/ansible/vars.yml`, as `upload_processor_client_id` and
   `upload_processor_client_secret`
3. deploy. `~/maw-media/scripts/logs.sh upload-processors` should have `takes Preview, View from ...` and
   `takes Play, Rest from ...`

On dev there is no deploy: `tools/upload-processor-dev-run.sh` runs one, and says where its id and secret go.

Without them uploads wait in the list of work, and nothing is lost. `systemctl --user stop
maw-media-upload-processor-heavy` pauses one: it finishes the photo it is at, and gives back anything longer, which
is then begun again from the start.

## Upgrading Postgres

Each postgres major keeps its data in its own directory (`pg-data/<major>`), and the upgrade carries the data
across with a dump and restore:

1. Set `pg_major` in `vars/maw-media.yml` to the new version (check the release notes' incompatibilities first)
2. `./deploy.sh pg-upgrade` and pick the environment - dev first, then staging, then prod

`dev` upgrades the local dev pod (the one `tools/db-dev-start.py` creates) with the same playbook, through
`inventories/dev.yml` and `vars/dev.yml` - it runs as you, needs no become password, and recreates the dev
container on the new image instead of deploying.  Stop the dev api (`dotnet run`) first: nothing stops it for
you, and anything it writes after the dump is lost.  The dev tools, the test harness and the schema deploy all
read `pg_major` from the same vars file, so every environment agrees on the version, and `db-dev-start.py`
has the same guard as the deploy below.

The site is down for a few minutes while it:

1. stops the api and dumps the old database with the new version's tools, into `pg-upgrade/<old>-to-<new>-<time>`
2. stops postgres and restores into a new cluster, then checks every role, table row count, sequence and the
   text search setup against the dump
3. moves the new cluster into place as `pg-data/<new>` and starts the new image on it - an application deploy
   for staging and prod (the schema is carried over by the restore, not redeployed), a new container for dev

If anything fails before that, postgres is restarted on the old version with its data untouched.  A plain
`./deploy.sh` refuses to start a new `pg_major` while only older data exists, so the upgrade can't be skipped
by accident.

The text search setup needs two things a dump does not carry, and the upgrade handles both:

- the hunspell and xsyn files (`src/db-postgres/tsearch_data`) are mounted into the new cluster, which can
  not restore the dictionaries without them
- `full-text-search/dictionary-english.sql` remaps pg_catalog's `english` configuration and
  `dictionary-xsyn.sql` configures dict_xsyn's `xsyn` - pg_dump leaves out built-in objects and extension
  members, so the upgrade reruns the full text search scripts (`pg_upgrade_predata_scripts` in the vars) between
  the schema and the data, before the materialized views compute their search vectors

The same is true of the nightly and pre-deploy dumps: restoring one into a new, empty cluster leaves `english`
stock.  Run the schema deploy after such a restore - it remaps `english` and rebuilds `media.category_search`.

Settings made with `ALTER SYSTEM` are not carried over - the upgrade lists any it finds so they can be reapplied.

Afterwards, the old data stays in `pg-data/<old>`:

- to roll back: set `pg_major` back and `./deploy.sh` - for dev, `podman rm -f dev-media-pg && tools/db-dev-start.py`
  (changes made since the upgrade are lost).  remove `pg-data/<new>` before upgrading again
- once happy: as the service account, `podman unshare rm -rf ~/maw-media/pg-data/<old> ~/maw-media/pg-upgrade/<run>`

When raising `pg_major`, also rerun `src/db-postgres/gen-tsearch-data.sh` and commit any change to the
dictionaries (for 19 they came out identical).

## Control Node Setup

1. Make sure python/pip are installed
2. `cd deploy/` within project
3. Run `./prepare-control-env.sh` - this creates the `.venv` and installs the
   pinned ansible, ansible-dev-tools and passlib
4. Enter the environment: `source .venv/bin/activate`
5. If you want to exit that environment, just run `deactivate`

`prepare-control-env.sh` is safe to re-run: the versions are pinned and installed
with `--upgrade`, so it converges an existing `.venv` to the pinned set rather
than leaving whatever was installed the day it was first created. Run it after
pulling a change that moves those pins.

To bump ansible, raise the versions in `prepare-control-env.sh`, re-run it, and
confirm `./check.sh` still passes.

The pins matter because the playbook depends on two collections -
`containers.podman` for `podman_login` and `podman_play`, and `ansible.posix` for
`authorized_key` - which move independently of this repo. They are pinned in the
same script, beside `ansible-core` rather than through the `ansible` package,
because the package still requires a core that can not run on Python 3.15 hosts
(see the script for detail). Pinning is what keeps two control nodes deploying
the same way.

## Managed Node Setup

1. Python needs to be installed (note: ansible is agentless, so that does not need to be installed on managed nodes)
