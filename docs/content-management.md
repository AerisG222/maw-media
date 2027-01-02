# Content Management

Status: **in progress** - phase 1 is built: groups (3.3), roles and permissions, disabled users and the audit (3.2),
and the email match fix (3.10). So is phase 2: managing users, api and screens (3.6 to 3.8), and sign-in links and
second sign-ins (3.10); and phase 3: a permission does what it says (3.4). So is phase 4, api and screens:
owners and drafts (4.1, 4.2), groups people own and sharing with them (4.3, 4.4), what had to change before strangers
are let in (4.6, 4.8), invitations (4.3), and adding photos to a category with approval (4.10). So is phase 5:
view only links, and joining from one (4.9). Phase 6 has begun, with one
category for each photo, uploading (5.1), and processing what is uploaded (5.2), for admins only so far. The rest is proposed; what is settled and what still needs deciding is in section 9
Last updated: 2027-01-02

Let people other than the primary admin create categories, upload photos and videos,
and look after them inside the application, with each person able to do only what they
have been given. Today all of that happens outside it, through the publisher (`src/MawMedia.Publisher`) and
desktop review tools, and every privileged action is gated on one group named `admin`.

The test of the design is one person's story. Anna, in the family, adds photos of a trip,
makes a group called "hiking friends", and sends each friend a link. They sign in and see
that trip and nothing else. The primary admin approved nothing, and did not need to know.
Section 4.7 walks through it.

The order is deliberate: users, roles and permissions first (phases 1-3), content
second (phases 4-8). Phases 1-3 are useful even if the rest is never built.

---

## 1. Where things stand

### What already helps

- Users, groups and memberships exist (`media.user`, `media.group`, `media.user_group`).
- Sign-in already leaves unknown people pending: `media.create_external_identity` stores
  an identity with no `user_id`. (It also links by email, which is a problem: see below.)
- Visibility is decided in one view, `media.user_media`, which every read path uses.
- Authorization is decided in the database functions, so there is one layer to change.
- The web app already has an admin area, bulk edit, and category and photo access cards.

### What is in the way

| today | why it matters |
|---|---|
| `media.group` means "who may see this"; one of its names, `admin`, also means "may do anything" | no way to give one person one ability. Splitting the two is section 2 |
| 33 functions call `media.get_is_admin` | each needs a decision - section 3.4 |
| ownership is `category.created_by`, and the publisher stamps every category with one hard coded admin id | nobody else can own anything |
| nothing manages users or roles: activating somebody is hand written sql | needs an api and screens |
| the `maw_media` db role has no `INSERT` on `media.category`, and no `DELETE` on it or `media.media` | the app cannot create or remove content |
| everybody signed in is assumed to be family or a friend of the primary admin | library totals are shown to all of them - section 4.6 |
| uploads land in a per-user directory and stop there | nothing turns them into media |
| scaling, metadata and video encoding live in the publisher, on the desktop | the server cannot process an upload |

### Problems found while reading, worth fixing whatever else happens

Found by reading code and config. Only number 0 has been reproduced.

0. *Fixed.* **Whoever holds a user's email address could become that user.** Section 3.10.
1. **Uploads are capped far below the intended 2 GB.** maw-gateway raises
   `client_max_body_size` to `2g` only for `location /upload`. The versioned route is
   `/api/v1/upload`, which falls to `location /` and nginx's `1m`. Android posts to the
   versioned route, so its uploads over 1 MB should be failing with a `413`. Past nginx,
   Kestrel's default limit of about 30 MB applies, as nothing raises it.
2. **Large uploads would be buffered in memory.** `IFormFile` spools to `/tmp`, which
   the pod mounts as a memory backed volume.
3. *Fixed.* **The two gps rules disagreed.** Setting one override asked whether you own *a*
   category holding the media, picked with `LIMIT 1` and no `ORDER BY`, so the answer
   could vary when it was in two. Setting many asked whether you are an admin.
4. (Fixed 2026-12-27.) **Place covers were served to anyone with a valid token**, including pending users,
   because that policy never checks that the account is active. The names are guids, so
   this is minor, but it would also apply to disabled users.
5. *Fixed.* `media.user.email` was not unique, and the match at sign-in was case sensitive.
   No reason for it was found in the history.
6. *Fixed.* **Search went stale.** Only the publisher's import, the schema deploy and the nightly
   maintenance timer refreshed `media.category_search`; the app's own role was not able to. Now the
   api does (5.3).

---

## 2. Vocabulary

- **Group** - people who may *see* the same things: `friend`, `family`. Categories are
  granted to groups, and a restricted photo names groups. This was `media.role`
  until the rename in 3.3. A **site group** belongs to the site and is run by admins, as all are today. An
  **own group** belongs to the person who made it, and only they decide who is in it.
- **Role** - a set of permissions, for what somebody may *do*: "gps editor",
  "contributor". A new table, taking over the name.
- **Permission** - one ability, from a fixed list defined in code and seed data.
- **Owner** - the user responsible for a category, a media or a group.
- **The library** - the content owned by the primary admin: everything there is today.
- **Primary admin** - the one account nobody else can disable, demote or edit.
- **Scope** - what a *client application* may ask for, from Auth0. Unchanged. A request
  needs both the scope (this app may do it) and the permission (this person may do it).

Groups and roles never mix: a group carries no permissions, a role grants no
visibility, and people are put in each directly. Roles are not assigned to groups. That
would be one more place to look when asking "why can this person do that?", and would let
a change to `friend` quietly hand an ability to everyone in it.

An earlier draft kept one `role` table with an `is_audience` flag saying which kind each
row was. A flag that every picker and writing function has to remember to check is two
tables pretending to be one; apart, the foreign keys make granting a category to "gps
editor" impossible.

---

## 3. Users, groups, roles and permissions

### 3.1 Permissions

A short list. Each one costs a rule, a test and a line someone has to understand.

| permission | allows |
|---|---|
| `category:create` | create categories, upload to them, and manage and share what you own |
| `category:contribute` | add photos to library categories you can see, shown to others once approved (section 4.10) |
| `category:publish` | share your own categories with a *site* group without review |
| `category:edit` | edit library categories: name, date, teaser, their media |
| `category:share` | change which groups can see library categories and photos |
| `category:delete` | move library categories or media to the trash |
| `gps:edit` | set and clear gps overrides on library media |
| `place:edit` | place tree, place covers, landmark types |
| `comment:moderate` | remove other people's comments on library media |
| `user:manage` | approve, invite and disable users, and choose their site groups and roles |

Starting roles: **contributor** (`category:create`), which is what Anna gets, and
**admin**. Everyone else needs no role at all, only groups. Others, such as "gps editor",
are made as needed.

Three rules cover the rest:

1. **The `admin` role holds every permission**, including ones added later. It is
   answered in code, not by rows, so it cannot be misconfigured.
2. **What you own is yours to run.** Owners need no extra permission to edit, share or
   delete their own content or moderate its comments, and the library permissions do not
   reach it: a gps editor cannot change Anna's photos, nor `category:share` her audience.
   Only she and an admin can. Owning a category
   also brings what sharing it takes: making groups, inviting people and making links.
   These are not separate permissions. The test is one function, `media.get_can_share`: you
   own a category, or could create one.
3. **You can never change what you cannot see.** An admin is the exception, as
   somebody has to be able to bring back what was hidden by mistake.

Site groups, roles and a role's permissions stay with admins: anyone able to change those
could give themselves everything. Own groups are safe to hand out because they carry no
permissions, and can only be granted what their owner may share (section 4.4).

### 3.2 Schema

```sql
-- done
media.permission       (code PK, label, description, sort_order)       -- seeded
media.role             (id, name, description, is_system, created, created_by)
media.role_permission  (role_id, permission_code, created, created_by) -- PK is the pair
media.user_role        (user_id, role_id, created, created_by)         -- PK is the pair

-- renamed with their rows (done, with owner_id)               column
media.role          -> media.group            + owner_id, kind
media.user_role     -> media.user_group       role_id -> group_id
media.category_role -> media.category_group   role_id -> group_id
media.media_role    -> media.media_group      role_id -> group_id

media.sign_in_token    (id, kind, token_hash, user_id, created, created_by, expires, used_at)   -- done. section 3.10
media.invitation       (id, token_hash, group_id NULL, created_by, created, expires,
                        email, revoked_at, accepted_at, accepted_by)   -- done. section 4.3
media.share_link       (id, token_hash, token_encrypted, category_id, label, created_by,
                        created, expires NULL, revoked_at, last_used)   -- done. section 4.9
                        + can_join BOOLEAN NOT NULL DEFAULT FALSE        -- done
media.share_link_join  (link_id, user_id, created)                       -- done. section 4.9
media.share_request    (category_id, group_id, requested_by, created,
                        decided_at, decided_by, approved)   -- done. PK is the first two

media.category         + owner_id, hide_locations  -- done. sections 4.1, 4.6
media.user             + access_changed            -- done. section 4.8

media.category_submission, and category_group + can_contribute   -- section 4.10

media.user             + disabled_at, disabled_by   -- done
                       + is_primary_admin BOOLEAN   -- done. partial unique index: at most one
                       + unique index on LOWER(email)   -- done

media.external_identity + unconfirmed               -- done. section 3.10
                        + rejected_at, rejected_by  -- done. keeps the pending list clean

media.audit_event      (id, created, user_id, action, subject_type, subject_id, detail JSONB)   -- done
```

- `group.kind` is `normal` or `personal` (section 4.2, done). Only normal
  groups can be renamed, or picked when restricting a photo.
- `group.owner_id` is null for a site group. Names are unique per owner, as clans are, but
  with `NULLS NOT DISTINCT` so site group names are unique too: Anna's "friend" and the
  site's `friend` can both exist. Tried on postgres 19. Code that finds a group by name,
  such as the publisher, must ask for the one with no owner.
- `is_system` marks the `admin` role, which cannot be renamed, deleted or edited.
- `admin` exists as both a role (may do everything) and a group (is shown everything
  published). Giving or removing the role does the same with the group, so the two cannot
  drift apart.
- `audit_event` is written by the writing functions, as there are no triggers here. Once
  several people can change access, "who did this?" needs an answer. So far it records
  sharing a category, restricting a photo, and a sign-in matched by email. The api can add
  to it, but not change or remove what is there.
- `external_identity` gets no `issuer` yet. While there is one provider every row would hold
  the same value, so it can be added and filled in when a second is first considered.

The primary admin is set by hand. The others are done from the Users screen (3.8), and are
here for when it cannot be reached:

```sql
-- the primary admin: once, in each environment
UPDATE media.user SET is_primary_admin = TRUE WHERE LOWER(email) = LOWER('...');

-- disable somebody, which takes effect within 30 seconds.  NULL puts them back
UPDATE media.user SET disabled_at = NOW() WHERE LOWER(email) = LOWER('...');

-- give somebody a role.  an admin also needs the admin *group*, to see everything
INSERT INTO media.user_role (user_id, role_id, created, created_by)
SELECT u.id, r.id, NOW(), a.id
FROM media.user u, media.role r, media.user a
WHERE LOWER(u.email) = LOWER('...') AND r.name = 'contributor' AND a.is_primary_admin;
```

### 3.3 Renaming role to group

**Done 2026-12-27**, in this repo, the web app and the publisher. The three have to be
released together, schema first.

- The rename is at the top of `tables/media.group.sql`, and runs once: it is guarded by
  `media.group` not existing yet. The deploy reruns every script, and `media.role` will
  exist again, as the new table. Without the guard, the next deploy would try to rename
  that one.
- It renames constraints too. Index names are unique in a schema, so the new `media.role`
  could not have `pk_media_role` while the old one still did.
- Checked by migrating the previous schema with rows in it, twice: who sees what, who is
  an admin and every row stayed the same, and the result matches a new database exactly.
  `user_media` changed only in names, so its timings were not measured again.
- The deploy that adds the new `media.role` gives its `admin` role to everyone in the site
  group `admin`, and switches `get_is_admin` over to it, all in one transaction - so no
  admin loses access. That happens once: a later deploy does not give the role back to
  somebody it was taken from.
- **An old publisher fails with an error**, as `media.category_role` is gone, rather than
  writing something wrong. So does a `category.sql` it generated that has not been run.
- **API**: `.../roles` became `.../groups`, taking **ids rather than names**, since a name
  no longer identifies one group. `GET /groups` answers with id, name and owner.
- **The old routes and functions were not kept for a release**, as first planned. Only the
  web app's access screens call them, and only admins see those. Between deploying the
  schema and the api, and in a browser still running the old web app, those screens fail;
  nothing else does.

### 3.4 Enforcement

`media.has_permission(_user_id, _permission)` is true when the user is not disabled and
is an admin or holds a role with it. `get_is_admin` stays, and also learns about disabled
users. The 33 functions that called it split like this, **done** in phase 3:

| functions | becomes |
|---|---|
| `bulk_set_` / `bulk_clear_media_gps_override`, `get_gps_override_review` | `gps:edit` |
| `set_place_parent`, `merge_places`, `set_` / `clear_place_cover`, `set_landmark_class_hidden`, `get_landmark_classes` | `place:edit` |
| `get_` / `set_category_groups`, `get_` / `set_` / `clear_media_groups`, `get_restricted_media`, `get_groups` | `category:share` for the library. The owner of what is owned, with the rules in 4.4 |
| face and person sync (6), jobs' location and landmark functions (10), `get_admin_summary` | stay admin |

The gps functions accept whoever owns the photo, and `set_category_teaser` (`category:edit`)
whoever owns the category. Which categories and photos somebody may change is decided in one place each,
as visibility is: `media.can_change_category` and `media.get_changeable_media`, which take
the permission that kind of change needs, and never let one reach what somebody else owns.

- Editing gps in bulk skips a photo you cannot see, and refuses the whole request for one
  you can see but not change.
- Only an admin can hide something from the admins, or choose a group somebody else made.
  This part of 4.4 and 4.5 is needed as soon as anybody else can share.
- The place tree has no such limit: `place:edit` reaches every place, whether or not you have
  photos there you can see, as the tree is everybody's and holds nobody's content.
- Nothing asks for `category:delete` or `comment:moderate` yet: what they allow is not built.

`has_permission` raises an error for a permission that does not exist, as a misspelt one
would otherwise work for admins and refuse everybody else.

In the api, `UserState` has the permission list, and `/auth/account-status` answers with
`permissions: [...]`. **`isAdmin` must stay**: Android's model requires it. Android
ignores unknown fields, so adding one is safe.

### 3.5 Disabling somebody

`get_user_state` stops returning a user id for a disabled user, so every api route and
asset check treats them as not active. State is cached for about 30 seconds; the disable
call also evicts their entry, so it takes effect at once.

What it cannot do is take back files already in their browser (up to a week, see
`media-restrictions.md` section 4). Their content and groups stay as they are, and an
admin can give them to a new owner. Users are never deleted, as too much history points at them.

### 3.6 Guarding against escalation

Enforced in the database, not only hidden in the screens. **Done**, apart from
invitations and leaving a group. `media.can_manage_user` decides who may change whom, and
lists the answers a refusal can have.

- **Nobody can manage a user who has more than they do**: not an admin, not somebody in the
  `admin` group, not anyone holding a permission they lack. That covers disabling, groups,
  roles and above all attaching a sign-in, which would otherwise be a way to become them.
  It is judged by the roles somebody holds even while disabled, or a disabled admin could
  be let back in by anyone.
- Two admins cannot remove each other at the same moment and leave none.
- The `admin` group is given and taken with the `admin` role, never by itself.

- Only an admin can add or remove the `admin` role, or change a role's permissions.
- `user:manage` cannot assign a role holding a permission the assigner lacks.
- `user:manage` cannot add anybody to the `admin` group either: that shows them everything.
- Nobody can add themselves to a site group, change their own roles, or disable themselves.
  Anyone can leave a group.
- An invitation can only ever lead into a group its sender owns, or none. It never gives a
  role, and never revives a disabled account.
- Nobody else can change the primary admin, other admins included.
- A site group that is granted a category or named in a photo restriction cannot be deleted;
  the refusal lists where it is used. A role still held by somebody cannot be either.

### 3.7 API

A new group, under a new `users:manage` scope so that a token from a client that does
not need it, such as Android, is useless here. Every route also takes the `user:manage`
permission. **The scope has to be added to the api in Auth0**, and to what the web app asks
for, before any of it can be used.

Done:

| | |
|---|---|
| `GET /access/users` | everybody let in, disabled or not, with groups, roles, sign-ins, and whether the caller may change them |
| `PUT /access/users/{id}/groups`, `/roles` | replace their site groups, or their roles |
| `POST /access/users/{id}/disable`, `/enable` | counts from their next request |
| `GET /access/pending` | sign-ins waiting, and those turned away |
| `POST /access/pending/approve` | a new user, with groups and roles |
| `POST /access/pending/attach` | give it to an existing user |
| `POST /access/pending/reject` | turn it away; it can still be approved |
| `GET /access/groups`, `/roles`, `/permissions` | for the screens |
| `POST`, `PUT`, `DELETE /access/groups`, `/access/roles` | admins only |
| `GET /access/audit?subject={id}` | who changed what; somebody who is not an admin sees only changes to people |

A refusal says why, in words meant to be shown. Members are changed on the user, not on the
group or role, so that there is one way to do it.

For sign-ins (section 3.10), also done:

| | |
|---|---|
| `POST /access/users` | set somebody up with groups and roles, before they have signed in |
| `POST /access/users/{id}/sign-in-link` | a link that adds a sign-in to a user. Shown only this once |
| `POST /access/users/{id}/sign-ins/remove` | remove one of their sign-ins |
| `GET /auth/sign-ins`, `POST .../confirm`, `.../remove` | your own |
| `POST /auth/sign-ins/start` | a code for adding another to your own account; takes the id token of having just signed in |
| `POST /auth/sign-ins/preview`, `.../complete` | whose account a link or code is for, and using it |

Pending identities are named in the request body, not the path: Auth0 ids contain `|`.
`/access` is for running the site. Own groups have their own routes, in section 4.3.

### 3.8 Screens

**Done**, in the web app's admin area, called **Users** as *People* already means faces.
The area opens to anyone with a page in it; `user:manage` brings these three.

- **Users** - whoever is waiting comes first, with a count on the admin nav item. Approving
  asks for groups in the same step and warns when there are none, because that person would
  find an empty site. Most people need only a group; roles are for those who help run things.
- **A user** opens over the list: groups ("can see") and roles ("can do") side by side, their
  sign-ins, disable, recent changes, and who invited them. What they own is not shown yet.
- **Add a user** sets somebody up, then opens them, to make the link they get in with.
- **Settings, Sign-in** is everybody's: their own sign-ins, and adding another.
- **Site groups** - members, and how much is shared with each. An admin can make, rename and
  delete them. Owners asking to share with one of them (4.4) are answered here, and count on
  the admin nav item. Groups people own are not listed: nothing in the api gives them to an
  admin yet.
- **Roles** - who holds each and what it allows.

**Everywhere else, done in phase 3**: what was shown to admins is shown to whoever holds the
matching permission. `_models/AccountStatus.ts` is the one place that knows the codes. The
Landmarks page needs `place:edit`, GPS Overrides `gps:edit`, and Data stays with admins. Bulk
edit opens for `gps:edit` or `category:share`, with only the cards that go with each.

**Sharing, done in phase 4**: an area of its own (`src/sharing/`), as it is about what is
somebody's own rather than the site. It is in the navigation for whoever has something there,
if only a group of somebody's that they can leave. Categories are not listed here: they are
found, and photos approved, where everybody already looks for them.

- **Groups** - who is in yours, adding and inviting, and leaving somebody else's.
- **Invitations** - make a link, and see what became of each.
- **Opening an invitation** (`/auth/invitation`) says who it is from before signing in. The
  token is after the `#`, and leaves the address before anything is drawn.
- **Photos** - the reader's own that no category shows: waiting for somebody else to approve,
  declined and why, or in no category. Kept apart from the categories, as somebody may no
  longer see the one a photo was meant for.

**The ordinary listing of categories does the rest**, for whoever has something to do there:

- **New** beside its title makes one, and opens it with the sidebar's cards about it.
- **Those with no photos yet** are listed first in their year, for their owner and for admins,
  and open like any other, saying so. Nobody else has them in a listing, and the api's ordinary
  reads leave them out, so the page asks `GET /categories/managed` when it finds none.
- **Marks**, in every listing: "yours", "your draft", "3 to approve", and for whoever added
  photos how many are waiting or were declined. An admin sees whose a draft is, and other
  owners' photos as "waiting" rather than theirs to approve. The app asks for
  `GET /categories/managed` and `GET /submissions` once and tiles look themselves up in them
  (`CategoryMarksContext`), so none of the listing functions has to return any of it.
- **Filters**: My categories, Drafts and empty, Pending photos. The library's categories that
  only admins see are not drafts here: they are meant to be that way.
- **A count of photos to approve** is on Categories in the navigation, and a line above the
  listing leads to them, whichever year or filter was used last.
- **In a category**, whoever runs it approves or declines what is waiting above its photos.
  Looking after it is in the sidebar while no photo is open: a **Category** card, for its name,
  date, teaser and, for an admin, its owner, and a **Sharing** card, for who sees it, who may add
  photos and whether locations are hidden. Whoever has `category:edit` gets the first of them on
  the library's categories, without the owner. Sharing says first who else already sees it, as they will
  read each other's comments. With a photo open the cards are about the photo, and they have
  those that edit it, and bulk edit, without holding a permission.

### 3.9 Why not row level security

Considered, with the Supabase and Neon guides as references, and **not recommended now**.

Both call for it where clients query the database directly through a data api, so that
policies are the only thing between a user and a table. Here the api is the only client,
and it calls functions that take the user and apply the rule. Adopting it would mean:

- **Speed.** A policy is a condition checked against each row, usually with a subquery
  behind it. That is the shape `views/media.user_media.sql` records measuring and
  rejecting, because it cost queries their parallel workers. The view is fast *because*
  it is a join.
- **Identity.** Postgres would have to be told who is asking on every pooled connection,
  and a missed reset would answer as somebody else. Today it is a visible parameter.
- **Gaps.** Policies do not cover materialized views, such as `media.category_search`, and
  ordinary views run as their owner, skipping policies unless told otherwise.

What it would add is real: a new function that forgets the check would return nothing
rather than everything. **A test gives most of that**: fail the build when a function
reads content tables without going through the visibility views or a permission check,
unless it is on a short list with a reason. A rough text search for exactly that, on
2026-12-27, found three: `get_stats`, deliberate then and changed since (4.6), and the two
single gps functions, which check ownership themselves.

Revisit it if anything other than this api ever queries the database for a user.

Worth borrowing from those guides:

- Supabase's role design is the one in 3.2: roles, role to permission rows, and one
  `authorize` function. Theirs puts the role in the token, so a change waits for the next
  token. Ours is looked up, so it applies within 30 seconds.
- Their signed file urls cannot be revoked one at a time, which is why links in 4.9 are
  rows in a table instead.

### 3.10 Who a sign-in belongs to

**The problem.** A known sign-in is recognized by its Auth0 id, which is right. An
*unknown* one was matched by email: `media.create_external_identity` found a `media.user`
with the same verified address and attached the new sign-in to it, whether or not that
user already had one. "Verified" means only that they control the address today.

Reproduced on 2026-12-27 with the real functions on a throwaway database: an admin signs
in, then a different account with the same address does. The second is attached to the
same user, and is an admin. Nothing records it or tells anybody.

Ways it could happen:

- An address changes hands: a lapsed domain, a former employer, a provider that reissues
  names. Google says Gmail addresses are not reissued, so a closed Gmail account is the
  mild case. An address at one's own domain is not covered by that.
- Somebody signs in through *another* method enabled in Auth0 which reports the same
  address as verified. This needs no address to change hands, only temporary access to
  the mailbox or a provider that verifies carelessly.

The standards are plain about it: OpenID Connect says issuer and subject together are the
only identifier to rely on, and that email must not be used as one. Google says the same,
and that its subject is never reused.

**Fixed on 2026-12-27, on its own, before anything else here** (not deployed until the
schema is): email matches only when nobody with that address has a sign-in yet. A second
account is left pending, the owner keeps access, and somebody set up ahead of time still
gets in. The cost
is that a person who starts using a second method lands in the pending list. Sign-ins
already attached are not touched, so check for unexpected ones too:

```sql
SELECT u.name, u.email, COUNT(*), ARRAY_AGG(ei.external_id ORDER BY ei.created)
FROM media.user u
INNER JOIN media.external_identity ei ON ei.user_id = u.id
GROUP BY u.id HAVING COUNT(*) > 1;
```

**Since phase 2: never by email at all.** A sign-in is attached to a user in only four ways:

1. accepting an invitation or join link, which creates a new user (phase 4)
2. **the person adding it themselves**, by signing in to both accounts (below)
3. opening a **sign-in link** for an existing user: one set up ahead of time, or one who can
   no longer sign in at all. Whoever makes it has to *check by some other means that it is
   them*. It works once and for an hour, or a week for a user nobody ever signed in as
4. an admin attaching one from the pending list. If its address matches an existing user
   the screen says so, as a warning rather than a suggestion

So a user set up ahead of time who has not signed in yet needs a link, or to be attached
once they appear in the pending list. To find them:

```sql
SELECT u.name, u.email FROM media.user u
WHERE NOT EXISTS (SELECT 1 FROM media.external_identity ei WHERE ei.user_id = u.id);
```

Links and codes are in `media.sign_in_token`, not with invitations as first planned.
Whoever uses one *becomes* that user, which an invitation must never do. A link also stops
working when whoever made it may no longer manage the user, or a manager could keep one
until its user is made an admin.

**Adding a second sign-in yourself.** Having several sign-ins for one user was the reason
`external_identity` was made, and matching by email was a shortcut to it. This asks for
proof of both accounts, rather than taking the address as proof:

1. Signed in as usual, the person chooses "add another way to sign in" in the settings, and
   signs in *again* with the account they have.
2. The api issues a one time code for that user, good for 10 minutes and one use.
3. The app sends them to sign in with the second account.
4. It names both and asks. On yes it sends the code, as the second account, and the api
   attaches that sign-in to the code's user.
5. The next time they sign in the old way, they are asked whether it was them.

The details that make it safe:

- *Signing in again at the start* stops somebody at an unlocked computer from quietly
  adding their own account, which would let them back in for good. The access token does not
  say when that was, so the app sends the id token too, and the api checks its signature,
  that it is for the same person and app, and `auth_time` (`RecentSignIn.cs`).
- **That has a limit.** Auth0 cannot make Google ask for a password again. If Google is
  still signed in on that computer, it may let anybody there through.
- *So the person is told.* A sign-in added to somebody who already had one is `unconfirmed`
  until they say, from another, that it is theirs. Until then it signs in like any other, but
  may not add, confirm or remove sign-ins, so it can neither hide itself nor shut them out.
- *The code stays in that browser*, and does not work as a link. Otherwise Anna could be
  tricked into attaching her account to somebody else's, and then uploading her photos to
  them. Naming both accounts before confirming is the second guard.
- A sign-in that already belongs to a user is refused, as is one that was turned away unless
  it comes with a link. Users are never merged this way, and disabled ones cannot do it.
- People can remove their own sign-ins too, though never the last. An admin can remove the
  last, and then send a link. Every change is audited.

It only works while the first account still does. So it is best done early; afterwards only
an admin can help. After that, email is only something to display.

Also:

- **The primary admin should add a second sign-in now that this exists**, since nobody else
  can recover them. Failing both, sign in with any account, so that it is waiting, and run
  this on the server:

  ```sql
  UPDATE media.external_identity
  SET user_id = (SELECT id FROM media.user WHERE is_primary_admin),
      rejected_at = NULL, rejected_by = NULL, unconfirmed = FALSE
  WHERE external_id = '...' AND user_id IS NULL;
  ```

- Admins should have two step verification on the account they sign in with.
- Auth0 can link accounts itself. It does not by default; check that no action or
  extension does it by email, or the same hole exists one step earlier.

**Could Auth0 do this for us?** Looked at on 2026-12-27, and not worth it:

- Account linking is not in Auth0's free plan, by its pricing page.
- It would not save much. Auth0 stores the link, but its documentation says the app must
  provide the screens and have the person sign in to both accounts. We would still need
  invitations, attaching from the pending list, and recovery.
- Linked accounts appear under the first one's id only, so leaving Auth0 would mean
  untangling them. Here, each sign-in stays its own row.
- Hosted alternatives are not automatically safer. Clerk, for one, links by verified email
  by default, which is the behaviour being removed here.

What *is* worth leaving
to the provider is everything about proving who someone is: passwords, resets, second
factors, suspicious sign-ins. This app should never do any of that.

### 3.11 Leaving Auth0

**Moderate work, and none of it in the design.** Users, groups, roles and permissions are
all in this database, so Auth0 only answers "who is this?". The larger job is reconnecting
people, not changing code.

| part | tied to Auth0 by | to move |
|---|---|---|
| api | standard token checks; authority and audience are settings. Assumes `/authorize`, `/oauth/token`, `/userinfo`, and scopes prefixed with the audience | settings, and read addresses from the discovery document |
| maw-www | standard OpenID Connect | settings |
| face publisher | one client credentials request to `/oauth/token` | address, perhaps form encoding |
| web app | `@auth0/auth0-spa-js`, used in `AuthContext.tsx` and `assetSession.ts` | swap for a standard client; one contained change |
| Android | the Auth0 SDK, in five files under `authorization/` and `di/` | the largest: login, stored credentials and refresh, and everyone must update the app |
| people | `external_id` is Auth0's own id | see below |

**People.** A new provider gives everyone a new id. For those using Google, Auth0's id
contains Google's own (`google-oauth2|<google id>`), so they can be matched exactly, if the
new provider passes that id on. For the rest, sign-in links from 3.10 do it: accept both
providers for a while and let people add the new one. Anyone with a *password* held by
Auth0 is the hard case: exporting password hashes takes a support ticket and is not
offered on the free plan, so prefer Google and similar sign-ins over passwords.

**Cheap things to do now that keep the door open:**

- When a second provider is considered, first store the `issuer` with each identity.
- Keep permissions out of Auth0: no Auth0 roles or metadata deciding anything. The plan
  already does this. Scopes stay few and coarse.
- `login.mikeandwan.us` is a domain of our own rather than Auth0's. Keep it that way.
- Keep Auth0's libraries behind the one or two files that use them now, and do not adopt
  Auth0 features the other candidates lack.

Do not switch or run a second provider until there is a reason. Any OpenID Connect
provider would do, hosted or self hosted; running one's own means being responsible for
the availability and patching of everybody's sign-in.

---

## 4. Owning and sharing content

### 4.1 Ownership

**Done.** `owner_id` on `media.category` and `media.media` says whose each is, and **null means the
library**, as it means the site for a group. It is separate from `created_by`, which is
history: an owner can change. It was not filled in from `created_by` either. The publisher
has one account make everything, so that account would have come to own the whole library, and
no permission would have reached any of it. The publisher needs no change: it does not name
the column, so what it adds is in the library.

An admin chooses, when making a category here, whether it is theirs or the library's.
Everybody else's is their own.

**An admin can change whose it is later** (`media.set_category_owner`,
`PUT /categories/{id}/owner`), to the library or to whoever could have made it, which takes
`category:create`. Owning one lets somebody make groups, invite people and make links, and that is for
a role to allow. `category:publish` is not needed: without it they ask before sharing with a site group,
as with any of theirs. Whoever loses the role keeps the categories they have.

- The photos in it that had the same owner go with it. What somebody else added stays theirs.
- Who it is shared with stays, but for the owner before, who then sees it only through a group.
- A restricted photo stays restricted, to the new owner in place of the old. One that only its
  owner could see is left to the admins when it goes to the library.
- What the owner before had asked to share is forgotten, and groups can no longer add to it
  once it is the library's.
- Its view only links keep working (4.9).
- Refused while one of the photos going to a person is the cover of a place, as only the
  library's can be (`media.get_is_private`).

**A media may only be added to a category by whoever owns it, or by an admin.** That goes for the
library's too: `category:edit` is for correcting what is there, not for showing it to more people. Without
this, adding a friend's photo to your own category would let you share it with your own
audience, because `user_media` shows a media through *any* category holding it.

### 4.2 Drafts and personal groups

A category under construction must be visible to its owner and nobody else, but visibility
comes only from groups. Adding "or you own it" to `media.user_category` would change the
busiest view in the system, whose shape was hard won (see the notes in
`views/media.user_media.sql`).

Instead, whoever owns something has a **personal group** with only them in it (`kind`
`personal`, one per owner). What they own is always granted to it, and a draft is granted
only to it and to `admin` (section 4.5). The views do not change, every read path is already
correct, and sharing with one person comes free.

**Done**, and it settled a few things:

- The group is made when somebody first needs one (`media.ensure_personal_group`), not with
  every user. Most people will never own anything, and each group adds to what the visibility
  views join.
- Nobody is shown it. Lists of groups leave it out, and replacing the groups of a category
  or photo keeps it, as the caller cannot have meant to remove what they were not shown.
  So nobody, admins included, can hide something from its owner.
- Draft is not a state that is kept. A category is one while it is shared with nobody else
  and no view only link to it works (`media.get_is_draft`), so sharing it or making a link is
  what publishes it. It is a draft again once the last of those is undone, or the link ends.
- A category with no photos has no tile, and is in none of the ordinary listings.
  `GET /categories/managed` has your own whatever is in them, and for an admin every draft.
  `GET /categories/managed/{id}` is one of them, or any other the caller may edit or share.
- The slug follows the name while it is a draft, then stays, because people have links to it.
  If another category that year has it already, it gets a number.

### 4.3 Groups people own

Anyone who owns a category can make groups and decide who is in them.

| | |
|---|---|
| `GET /groups/mine` | the groups you own, and those you are in |
| `POST /groups`, `PUT`, `DELETE /groups/{id}` | create, rename, delete - yours only |
| `GET /groups/{id}/members`, `PUT`, `DELETE /groups/{id}/members/{userId}` | see, add and remove members; removing yourself is leaving |
| `GET /groups/people` | who you may add, with the groups of yours they are in |
| `GET`, `POST /invitations`, `DELETE /invitations/{id}` | list, create and revoke, with or without a group |
| `POST /invitations/preview`, `POST /invitations/accept` | who is asking and to what, before signing in; then join. The token is in the body, as an address ends up in logs |

`GET /groups` stays the list to choose from for the *library*, for `category:share`. What an
owner may choose depends on the category, so it comes with it: `GET /categories/{id}/sharing`.

- Members see a group's name and owner, not who else is in it. The people you can pick
  are those you invited, share a *site* group with, have in a group of yours, or whose group
  you are in, so nobody can browse everyone on the site. Two people in Anna's group are not
  shown each other. An admin can pick anybody.
- The owner sees members with name and verified email, to spot anyone unexpected.
- Deleting a group takes its access with it. That is refused while a photo restriction
  names it, because removing the last group from a restriction would *unrestrict* the
  photo; the refusal lists them.

**Invitations are what remove the primary admin from the loop.** Without one a new person
signs in and waits in the pending list, so owning a group would still mean waiting for
approval. **Done**.

**The site is by invitation only.** Sign-up stays open in Auth0, as an invited friend has to
be able to make an account and Auth0 cannot know who was invited. An account gives nothing by
itself: without an invitation the page says so, and does not suggest that approval is on its
way. They are still on the pending list, for an admin who knows them.

1. Anna creates a link for "hiking friends" and sends it herself, by text or however she
   likes. The site needs no way to send email.
2. The friend opens it, sees who it is from, and signs in.
3. Accepting creates their account and puts them in that one group. No role comes with it.
   Somebody who already has an account just joins the group.

The group is optional. Without one the person simply becomes somebody Anna can add to
groups later, once she has decided which photos suit them. Until then the site is empty
for them, so the accept page says that Anna has not shared anything yet, and Anna sees
them listed as new. No table is needed for this: an accepted invitation *is* the record of
who invited whom.

Different groups can see different parts of one category: share it with both, then
restrict some photos to one of them, as admins do today.

An invitation works once, expires after 7 days, can be revoked, and can be tied to an email
address, which then has to be verified. That narrows who may use the link, and never lets
anybody in by itself. Only a hash of its token is stored. A forwarded link could let in the wrong
person, which single use limits and the member list reveals. No more than 20 can be waiting per person. Accepting must work for somebody signed in but not yet active, so
it is the one write that takes the Auth0 identity rather than a user id.

Whether a link still works is asked when it is opened (`media.get_open_invitation`), so it
stops with its sender being disabled or losing what let them invite, and with its group being
deleted. Accepting is refused:

- for a sign-in an admin turned away, and for somebody disabled: an owner's link does not
  overrule an admin
- when a user already has that email address. It is probably them, signing in another way, so
  they are told to sign in as they did before and open the link again. It never makes them
  that user (3.10)

Whoever has `user:manage` can invite people to a site group as well, but not to `admin`.

An admin sees every account with who invited it, and can disable any of them. That is
oversight after the fact, not approval.

Invited friends cannot invite anybody themselves: they own nothing. If one wants to
bring someone else, they ask Anna.

### 4.4 Who an owner may share with

| target | needs |
|---|---|
| your own groups | nothing more - no review, ever |
| a person you share a group with | nothing more |
| a site group you are in | review by an admin, unless you hold `category:publish` |
| a group somebody else owns | not possible |

**Done**, in the database and api. One function decides it, `media.get_category_sharing`, which
the sharing screen lists and `media.set_category_groups` accepts from:

| | |
|---|---|
| `GET /categories/{id}/sharing` | the groups it is shared with or could be, which need review, and the people |
| `PUT /categories/{id}/groups` | the whole list of groups. Refused with `needs_review` if one has to be asked for |
| `PUT`, `DELETE /categories/{id}/people/{userId}` | share with one person, or stop |
| `PUT`, `DELETE /categories/{id}/share-requests/{groupId}` | ask for a site group, or take that back |
| `GET /access/share-requests`, `PUT /access/share-requests/{categoryId}/{groupId}` | what is waiting, and an admin's answer |

- A group a category already has may stay, whoever put it there. Taking an approved site
  group away means asking again to bring it back. One that was declined can be asked for again.
- An owner may share with nobody, which makes it a draft again, and may hide a photo of theirs
  from everybody but themselves and the admins. An empty list is refused from anybody else.
- A photo restricted to some groups stays hidden from people the category is shared with by
  themselves, as they are not seeing it through one of those groups.
- **Review is per group, not per category.** Anna can share with her friends at once while
  her request to share with `family` waits in `media.share_request`.
- Nobody can add to a group somebody else owns, because everyone in it would start getting
  photos its owner did not choose.
- Being shown something never lets you share it on: only an owner grants access, and
  section 4.1 stops a photo being carried into another category.
- Adding a person to a group shows them everything already shared with it. The screen says
  how many categories that is before adding them.

### 4.5 Access for the primary admin

An admin **sees everything, but is not asked**. For now:

- Every category, drafts included, is always granted to the `admin` group, and that cannot
  be removed. A photo restriction set by a non-admin includes `admin` too.
- It appears in an admin's normal browsing like anything else. Whose it is, is only marked on
  a draft. If that becomes crowded, add a filter to the listings.
- **Owners are told so** in the sharing screen: "also visible to the site admin". Someone
  should not discover later that private meant "private, except".

An admin can still hide a photo from themselves, as `media-restrictions.md` describes.

### 4.6 People the primary admin has never met

Until now everyone with an account was family or a friend. Invited people are not, so
whatever is shown to everybody signed in has to be looked at again. Visibility itself holds
up: somebody in one group sees that group's categories, and their places, people and
search results follow from that. What does not follow from it:

| shown until now | effect on an invited friend | change |
|---|---|---|
| stats, for the whole library (names of hidden categories are withheld) | they learn its size, year by year | **done** - count only what the caller can see, for everybody |
| comments, on a photo shared with several groups | each group reads the other's comments and names | **done** - said when sharing with a second group |
| map and gps | they can see where Anna's photos were taken, home included | **done** - `PUT /categories/{id}/hide-locations` |

**Stats** are counted when asked, rather than read from a view refreshed each night. That
costs about 0.7s for the whole library, nearly all of it adding up file sizes.

**Hiding locations** hides them from everybody a category is shared with, but not from its
owner or the admins. `media.user_located_media` is the one place that is decided, and
everything that gives a location away goes through it:

- coordinates, places and landmarks
- the metadata of a photo, where `media.strip_locations` takes out every field that holds a
  position or names a place. On the dev restore none was left in 32,498 located photos,
  other than a camera naming its time zone
- search: a town finds the category for its owner only, by a second search vector without
  places in it. Hiding takes effect at once, without waiting for search to be refreshed

Whoever has `gps:edit` cannot change a location hidden from them: it would look missing.
What this does not reach is what people write: a category's name, its comments, and a
photo that shows where it is.

**Place covers stay visible to everyone signed in.** They are chosen to have no people in
them precisely so that they can be shared freely. Two things keep that true: the picker
says so, for anyone else given `place:edit`, and a cover may only
come from the library, so nobody can publish Anna's photo to everybody. Nor may it come from
a category that hides locations, as a cover says where it was taken; and a category with a
photo that is a cover cannot start hiding them until another is chosen
(`media.get_is_private`). Pending and disabled accounts are
refused, which fixes problem 4 in section 1.

### 4.7 The story, end to end

1. The primary admin gives Anna the contributor role, once. Nothing after this needs them.
2. She creates "Presidential Traverse 2027" and uploads to it. Only she can see it.
3. She creates "hiking friends" and sends four links. Three friends have never signed in.
4. She shares the category with the group. The friends see it, and none of the family's
   categories, photos or totals.
5. She hides two photos from the group with a restriction.
6. A friend comments, which Anna can remove. They have no way to share her photos on.
7. She removes one friend. Their access ends within 30 seconds, apart from what their
   browser already holds.
8. She asks to share it with `family`. That one waits for the primary admin.

This is also an integration test, `ContentStoryTests`, run through the api as four different
users, with seeded media in place of uploads. Removing somebody's comment (in 6) is not in it, as
nothing lets an owner do that yet; nor is 9, which is phase 5.

9. Her grandmother only wants to look, so she sends her a view only link
   (section 4.9). She likes it enough to press "keep access", signs in, and Anna later
   moves her into "relatives".

### 4.8 Clients that sync

They learn of changes through `category.modified`. Adding a person to a group does not
touch it, so Android would never fetch the older categories they gained, nor drop the
ones they lost. This becomes routine once people run their own groups. `account-status`
has an `accessChanged` time; a client seeing a new value resyncs from scratch.

The server's half is **done**: `media.mark_access_changed`, for joining or leaving a group and
for losing a category. Being given one is not marked, as sharing it changes its `modified`.
A single photo being restricted is not marked either, and does not change `modified`: a client
that already has it keeps it until it next fetches that category. The clients have yet to use
any of this.

### 4.9 View only links

A link anyone can open, with no account, until it is turned off or reaches an end date,
if it was given one.

| | group invitation | view only link |
|---|---|---|
| to look, the person needs | an account | nothing |
| you know who looked | yes | no, unless they join |
| you can cut off one person | yes | no, only everyone using that link |
| comments, favorites, search, download all | yes | no, unless they join |
| if forwarded | works once | works for anyone |

So a link suits "have a look", and a group suits people you will keep sharing with.
Several links to one category, each with a label, allow turning off one of them.

**What a link shows**: one category, with its name, date, photos and videos. Never
comments, names of people, places, gps, exif, or originals. **A restricted photo is never
shown through a link**, whatever groups it lists. Changes to the category show at once.
The published files carry no gps of their own: the publisher strips metadata, and 40
sampled files had none.

**How it works**

- `media.share_link` finds a link by the hash of a long random token. It also keeps the
  token encrypted, with the keys the api already has, so that its owner can copy the link
  again when reviewing it. The database alone does not give away working links.
- Turning a link off sets `revoked_at`. Whether a link works is asked of the database for every
  request, files included, and nothing is cached, so turning it off or reaching its end date
  takes effect at once. The cookie never outlives the link. What a browser has already loaded
  it may go on showing for up to an hour.
- Its own small set of routes, `/shared/...`, and its own view, `media.link_media`. A link
  is *not* a pretend user passed to the existing functions: that would open every present
  and future route to it, and safety would depend on each one remembering to refuse.
  This makes a second visibility rule, so it is kept to one view, next to `user_media`.
- The token sits after the `#` in the address, which browsers do not send to servers, so
  it stays out of logs. The page trades it for a cookie that lasts an hour, as
  `AssetSessionExtensions` already does for images, and trades it again when that ends. The
  cookie names one link, and the browser sends it only to that link's own address under
  `/shared`, so two links can be open at once. It is no sign-in, so no other route has a user
  to find in it. Being signed in makes no difference to what a link shows.
- Files are asked for by id, at `/shared/{link}/files/{file}`, rather than under `/assets`: their
  names there would tell more than the photo does.
- Videos are shown at full hd at most. The 4k ones reach 5.9 GB, against 840 MB, and anybody
  may open a link.
- These are the first routes that serve photos without a sign-in, so: a request limit at
  the gateway, `noindex`, no caching by shared proxies, and tests that every other route
  refuses the cookie.

**Who**: anybody, for categories they own; for the library, admins and `category:share`.

**How long**: until it is turned off. That is the default, with nothing to choose. An end
date and time can be set when making the link or at any time after, in the owner's own time
zone. There are no preset durations.

**A link belongs to the category**, and not to whoever made it. It works until it is turned off
or reaches its end date, whoever owns the category by then. So changing the owner leaves links as
they are, and so does disabling somebody: what they had sent is turned off from the list, if it
should be. Making a link depend on its maker was tried and dropped, as a change of owner then
needed a question of its own about them.

**Reviewing them**: whoever may share a category has a list of its links, whoever made them, so
that a new owner sees what the last one sent, and can turn it off. An admin has everybody's. It
shows category, label, created, last used, end date if any, and how many joined. As most
links will have no end date, this list is what keeps old ones from being forgotten, so it
can be sorted by last used.

- **Change the end date**: set, move or remove it. The address stays the same, so nobody
  needs a new one. It works on a link that has already ended too.
- **Turn off** is final. A link switched off because it got loose should not be brought
  back by mistake; make a new one.

**Keeping access: joining from a link**

A link can offer "sign in to keep access". The person looking decides whether to take it.

1. Anna ticks *let people join* when making the link, or later (`can_join` on
   `media.share_link`). Only the category's owner or an admin can, as with sharing it with one
   person.
2. Someone viewing chooses "Sign in to keep access" and signs in, at `/auth/keep-access`. Their
   account is created if needed, by the same function as when accepting an invitation
   (`media.let_in`), and the category is shared with them by themselves (4.4). No group, no role.
3. From then on they see the category by signing in, like anybody it is shared with.
4. Anna sees them under that link, by name and email, and can **move** them into one of her
   groups that has the category, or remove them. They are among the people she knows from then
   on, so she can also add them to any other group.

An earlier version of this plan gave each link a hidden group of its own, and one for each category
was considered. Sharing with one person already did all that was wanted of it, so there is only `media.share_link_join`, which says who came
by which link and gives no access itself.

What follows from this:

- **Those who joined outlast the link.** That is the point, but it means a link that
  ends tomorrow can lead to lasting access. The tick says so, it starts unticked, and turning a link off
  asks whether to remove the people who joined through it as well.
- Unlike an invitation, a link can be used by many, so a forwarded one can bring in
  strangers. They get only that category, and Anna can see and remove them. Unticking it
  stops new joins and leaves the link working. Disabling the category's owner stops them too.
- Somebody removed cannot come back by the same link with that account. They could by another
  link to it that lets people join.
- Joining shows a little more than the link did: comments, and places and gps unless she
  hid locations. Restricted photos stay hidden, as those are for groups.
- A disabled account cannot come back this way, nor can a sign-in an admin turned away.
- Somebody who sees the category already has nothing to keep, and is not listed as having joined.
  Once signed in they are told so, and taken to it.

Sharing a few chosen photos rather than a whole category is left out at first.

### 4.10 Adding to somebody else's category

**Done**. This is about media that exists already. A file is uploaded to a category (5.1), and is to go through the same once something is made of it.

A cousin was on the same trip and has photos to add. They can, but nobody else sees them
until the owner or an admin approves. So a category can hold published and unpublished
photos at once.

**Who may add**

| category | who may add | who approves |
|---|---|---|
| in the library | `category:contribute`, for categories they can see | an admin |
| owned by somebody | members of a group the owner lets add photos to that category | the owner, or an admin |

- The second row is a tick beside each group in the sharing screen, off by default, kept as
  `can_contribute` on `category_group`. It is not the permission, because a permission
  comes from an admin: Anna could not let her hiking friends add photos without asking for
  a role for each. It also keeps rule 2 in section 3.1: holding `category:contribute` does
  not let anybody add to Anna's categories.
- Photos added by the owner or an admin are published at once. They may choose to add them
  unpublished, to sort through first.
- Approving is for the owner and admins alone (`media.can_approve_media`), also in the
  library: not for whoever has `category:edit`.
- Adding is all it allows: not editing the category, its teaser, or anyone else's photos.

**Unpublished photos are kept apart**, in `media.category_submission`, and get their
`category_media` row only when approved. A `published` column on `category_media` is the
obvious way, and was rejected: 19 functions and views read that table, among them search,
category tiles, random photos and stats. Each would have to remember the check, and one
that forgot would show an unapproved photo to everybody. Apart, forgetting shows too
little rather than too much, and `user_media` does not change.

```sql
media.category_submission  (category_id, media_id, submitted_by, created,
                            declined_at, declined_by, reason)   -- PK is the first two
media.category_group       + can_contribute BOOLEAN NOT NULL DEFAULT FALSE
```

**Who sees an unpublished photo**: whoever added it, the category's owner, and admins.

- They see it in the category itself, marked "waiting for approval", from a separate
  request that the page adds to the normal one. Everybody else gets the same answer as
  today, with no count or hint of what is waiting.
- `get_media_file` and the details of a single photo are the two reads that must learn
  about it, through one function, `media.can_see_unpublished_media`. The file check runs per
  thumbnail, so this is only tried after `user_media` says no. The same function lets
  everybody see their own photos wherever they are, or are not.
- It has no comments or favorites, and never appears through a link.

**Approving**

- Done in the category, by who added them, singly or in bulk. The listing marks and filters
  the categories with something waiting (3.8).
- Approving moves the row to `category_media`, updates `category.modified` so that syncing
  clients fetch it, and has search refreshed. A name already used in the category gets a
  suffix.
- A photo can be restricted while approving it, in one transaction, so it is never briefly
  visible to the whole category.
- Declining keeps the photo for the person who added it, with the reason if one was given.
  It is not deleted: it is their photo, and may be the only copy here. They can add it
  elsewhere or bin it. They cannot add it again to the same category, but the approver can
  still approve it, until it has gone elsewhere.
- Approving and declining are written to the audit.

**Whose photo is it?** Still the person's who added it.

- The category's owner can take it out of the category, restrict it or make it the teaser,
  but not edit or delete the photo itself, or put it in another category (section 4.1). One
  they take out is left as declined, so that whoever added it is told.
- Taking out the teaser puts the earliest unrestricted photo in its place, and the first
  photo in a category becomes its teaser, as a category without one is in no listing.
- **Moving** one to another category takes deciding about both (5.1), and is for the owner's own
  photos. An admin can move anybody's, and the library's.
- A library photo cannot be taken out of its category: nobody could find it again.
  That waits for the trash (section 6).
- Whoever added it can withdraw it at any time, approved or not (once approved only through
  the api: there is no button for it yet), and always sees their own
  photos in their tray, even after losing access to the category.
- Once approved it is seen by whoever the category is shared with, **including groups and
  links added later**. The add screen says so, as they are trusting the owner with that.
- It counts towards the quota of the person who added it. There is also a limit on how many
  each person can have waiting, 1000, so that nobody can flood a queue. What they upload for
  approval counts from the moment it is sent (`media.get_approval_room`).

| | |
|---|---|
| `PUT /categories/{id}/groups/{groupId}/can-contribute` | let a group add photos, or stop |
| `GET /categories/{id}/submissions` | whether you may add, and what is waiting there as far as you may know |
| `POST /categories/{id}/media`, `POST /categories/{id}/media/remove` | add photos, or take them out or withdraw them |
| `POST /categories/{id}/media/move` | put photos that are in it into another category instead |
| `POST /categories/{id}/submissions/approve`, `/decline` | decide, for some groups only or with a reason |
| `GET /submissions` | everything waiting for you, and what you added |
| `GET /submissions/unfiled` | your own photos that are in no category: the beginning of the tray |

Each change is to all the photos named or none, so a screen never has to work out which
half went through.

---

## 5. Uploading and processing

```
browser / android --chunks--> api --> /media-upload + media.upload row
                               ^  \
              claim, fetch,    |   --> media.processing_task rows, thumbnails first
              send results     |
                               |
        +----------------------+----------------------+
  upload processors on the server           upload processor on another machine
  one for thumbnails, one for the rest      only if the server turns out too slow
```

### 5.1 Getting files in

**Done**, but for what this section says comes with processing.

- **Chunked and resumable**, 8 MB a request, streamed straight to `/media-upload`.
  This avoids all the limits in section 1, and a dropped connection costs one chunk.
- With routes of our own rather than [tus](https://tus.io), which was the first candidate. What tus
  takes care of, a chunk going where the file ends, is one check here. The rest would have been
  ours to add around it: whose file it is, how much they may send, and whether they have it already.

| | |
|---|---|
| `GET /uploads` | what you sent that nothing was made of yet, how much more you may, and the size of a chunk |
| `POST /uploads/find` | what to do with each file, before sending any |
| `POST /uploads` | make room for one |
| `PUT /uploads/{id}/content?offset=` | the next chunk. One that does not go where the file ends gets a 409, with where it does |
| `GET /uploads/{id}` | how much of it is there, to carry on after a broken connection |
| `POST /uploads/{id}/copy` | the same file in another category too |
| `GET /uploads/{id}/original`, `DELETE /uploads/{id}` | give it back, or throw it away |

- How much has arrived is the size of the file on disk, not what the database says: the api could
  stop between writing the one and the other.
- The gateway's limit stays small, a little over one chunk, rather than being raised past the
  2 GB it was meant to be. That would not have been enough: of the 1,647 videos there were in
  December 2026 half are under 90 MB and 99% under 1.9 GB, but 14 are over 2 GB, and the
  largest, 4K from 2025 and 2026, are 16, 13 and 6.6 GB.
- The largest file accepted is a setting, 20 GB to begin with. It is there to stop mistakes; what
  protects the disk is how much each person may upload in all.
- `media.upload` holds one row per file; what each status means is said there. What is left to do
  to it is in `media.processing_task` (5.2).
- Hashing 20 GB takes minutes, longer than the gateway waits for an answer. So the last chunk only
  sets `checking`, and `UploadChecker` does it in the background. What is to be checked is read from
  the database, so nothing is forgotten when the api stops.
- The app sends photos before videos, and small files before large ones, as nothing can be made
  of a file until all of it is here. Whoever is uploading sees their own copy of each photo at
  once, straight from their device where the browser can show it.
- Each user has a quota, 50 GB unless `media.user.upload_allowance_bytes` says otherwise, which has no
  screen yet. Admins have none. Uploads are refused when they would leave the disk less than 20 GB.
  All of these are settings (`UploadConfig`).
- In the app, a category has an Upload button, takes files and folders dropped on it, and lists what was sent to it that is not shown yet. A
  panel on every page says how far things are, as sending goes on while looking at something else.
  Closing the page stops it, and choosing the same files again carries on.
- `media.create_upload` lets only admins in for now, in one block to take out; `canUpload` in the app
  is the same.

**Where they go**

```
/media-upload/{user id}/2027/2027-01-01/{upload id}/part        while it arrives
/media-upload/{user id}/2027/2027-01-01/{upload id}/original    once whole, renamed in place
/media-assets/uploads/2027/2027-01-01/{media id}/{scale}/{slug}.avif  what is made from it (5.2)
```

- A folder for each person, in it one for each year and day, and in that one for each file. So none has to hold
  thousands, and somebody looking on the disk can find what was sent when. The day is in the id already, which is a
  uuid v7, so it is not stored, and a file is found by its id alone (`DateFolder`). It is the day in utc: what is
  sent in the evening in America is under the day after.
- Nothing of the path comes from the
  uploader, so no name can escape it, clash, or be one the disk refuses. The folder says who
  uploaded the file, and stays the same if its category or its owner changes later.
- **The original is not moved again.** The two areas are separate mounts, so moving would be
  copying, up to 20 GB. It also stays apart from everything `/assets` can serve: an original
  carries gps and more, and is only handed out by a route that checks who asks.
- An upload nobody has added to for 7 days is removed, with what had arrived.
- The archive (5.3) has the same folders, with the file under its own name. Where each is, is kept
  with the media (`archive_key`), and who sent it, when, and what became of it only there.
- The old routes, `/upload`, stay until the Android app uses the new ones. They put files directly in
  the user's folder, by name, so the two do not meet. Production had none on 2026-12-31.

**Keeping names**

- The name is kept in `media.upload.file_name` exactly as sent, in any language: today's routes
  refuse accents, brackets, and so `IMG_1234 (1).jpg`. Only a path in front of it is dropped, and
  one with control characters, or over 255 characters, is refused.
- Whoever uploaded it, whoever approves it, and admins see it, and downloading the original gives it
  back under that name. Whoever approves it only until they have decided: the original says where it
  was taken and more, and looking first is all they need it for. In the app that is a button while
  looking closer at a photo that waits. The browser holds the whole file before saving it, so a very
  large video shows nothing for a while.
- The **slug**, which is in addresses and so seen by everybody, is made from it as the publisher
  does: `IMG_1234 (1).jpg` becomes `img-1234-1`. One with nothing left, such as a name in Chinese,
  gets when it was taken instead, or else `photo` or `video`. One already used in the category gets
  a suffix, as in 4.10.
- Two different files may have the same name. Cameras start again at `IMG_0001`.

**Avoiding duplicates**

**A photo is in one category, or in none yet, and never in two.** That is how all 174,892 were in
December 2026, when it became a rule. It keeps simple who owns a photo, who sees it, what a
restriction means, and what deleting it does: none of them has to ask about the other categories it
is in.

So the same file, byte for byte, is kept once **in each category, for each person**, whatever it is
called.

- Only the uploader's own files are compared. If Anna and Max both upload a photo there are two,
  with an owner each, who can edit, restrict or delete theirs. Nor is either told that somebody else
  has it, which would let anybody find out by trying.
- The api works out the sha-256 itself once a file is whole, before anything is made of it
  (`checking`). A unique index on the uploader, the category and the hash is what decides, so the same file sent
  from a phone and a laptop at once is still kept once.
- **To save sending it at all**, the app asks first, with name, size, and date for every file, and
  the hash for those under 200 MB, which a browser can work out quickly. The answer for each is:
  send it; carry on from here, if part of it arrived before; or you have this. For larger ones the
  same name and size only brings up a question, as that is no proof.
- What the app says is only ever a hint. As it is only asked about their own files, a made up hash
  gets nobody anything.

What happens to one they have already:

| it is | then |
|---|---|
| in this category | nothing, and it says so |
| in no category | that one is added here |
| in another category of theirs | it says which, and offers to **skip** it, **move** it here where they may, or add a **copy** |
| in the trash (section 6) | it is offered back |
| no longer theirs, or was refused or deleted for good | it is uploaded as if new |

- **A move** keeps everything about it: comments, favorites, people, corrections. It takes being the
  one who decides for both categories, and is refused while the photo is restricted to a group the
  new one is not shared with. `media.move_category_media` does it, from the upload dialog and from
  bulk edit.
- The upload goes with its photo, so `media.upload.category_id` is where the photo is, or where it was
  last. So a move, or adding one from no category, is refused where the other category has the same
  file already, and also where that one was since taken out. Adding that one again is what to do then.
- **A copy** is a photo of its own from then on, and nothing is sent twice. Its file is a hard link: a
  second name for the same bytes, which takes no time and no room, and stays when the first is
  deleted. It counts towards the quota again. It has the name, date and place of the first, but
  no comments, favorites or people, and **no restriction**, which the app says when the first has one,
  as whoever the new category is shared with will see it. Search and statistics count both.
- For a photo offered to somebody else's category (4.10), a copy is the usual answer: the person
  keeps theirs where it is.
- A row stops counting for the unique index once its photo is no longer theirs.

How it is enforced (**done**):

- `category_media` has a unique index on `media_id`, and `category_submission` one on those waiting.
  `media.reserve_media` sees to a photo not waiting for one category while it is in another, which no
  index can, and whatever adds a photo to either table asks it first.
- Adding or approving one that is in another category, or waiting for one, is refused. One that was
  declined is free again, and is offered with those in no category.
- The `DISTINCT` in the read functions, from when there could be several, does no harm. It is to be
  taken out only where measuring shows that it helps.

Not caught by this, and accepted for now:

- **A file over 200 MB that was taken out of the category**, sent again to the same one: it is only known
  to be the same once it has arrived, and is then called a duplicate, though the category does not show
  it. It is among the photos in no category, to be added from there.
- **The same picture in a different file**: edited, resized, sent through a chat, or turned from heic
  into jpeg, which iPhones may do while uploading from a browser. To be tried on one. Finding ones
  that *look* alike belongs with culling (section 6), where a person decides.
- **What the publisher put in the library**, which has no owner and no hashes. An admin uploading one
  of those gets a second copy. The hashes could be worked out on the desktop, where the originals
  are, if that turns out to matter.

### 5.2 Processing

**Done**, and to be deployed: the list of work, the routes to it, the program that does the work, and two of it on the
server, which between them do all stages.

The api never processes anything itself. It keeps a list of work, and **upload processors** ask it
for some: one program, `MawMedia.UploadProcessor`, in one image, that can run beside the api, on
another computer, or both. Which work each takes is configuration.

**Thumbnails come first, for everybody.** A file is split into tasks, in stages, and no task of a
later stage is handed out while one of an earlier stage is waiting that the processor could do:

| stage | makes | then |
|---|---|---|
| 1. preview | checks the file, reads its metadata, and makes `qqvg`, `qvg`, both `-fill`, and `nhd`; of a video, those of its poster | it shows in the app |
| 2. view | `full-hd` of a photo, or of a poster | a photo can be looked at properly |
| 3. play | a video at `nhd`, and the small moving previews | a video plays |
| 4. the rest | everything larger, and `full` | nothing is missing |

Within a stage the tasks alternate between people, so that one adding 2,000 photos does not hold up
another adding three.

**What the first stages take**, measured on the desktop on 2026-12-31 with made-up files, a 48 megapixel photo
and a 4K video, and two threads for the photos:

| | time | memory |
|---|---|---|
| thumbnail of a jpeg, decoding only as much as is needed | 0.2 s | 50 MB |
| thumbnail of a heic, which has to be decoded whole | 2.5 s | 790 MB |
| `full-hd` of a jpeg, likewise | 0.5 s | 230 MB |
| frame for the poster of a 4K video | 2.8 s | 230 MB |
| 5 s of video at `nhd` | 2.7 s, on 32 threads | 1.0 GB |

**What stages 3 and 4 take**, measured there on 2027-01-01 in the container, with real photos and a real 4K video
at 60 frames a second:

| | cores | time | memory |
|---|---|---|---|
| play, a 4K video | 4 | 8 s for each second of it | 0.8 GB |
| | 8 | 4 s | 0.9 GB |
| the rest, a 4K video | 4 | 30 s for each second of it | 11.6 GB |
| | 8 | 18 s | 11.7 GB |
| | 16 | 8 to 15 s, by what is in it | 12.1 GB |
| | 32 | 9 s | 11.9 GB |
| the rest, a 4K video in 10 bit, as phones make for hdr | 8 | 20 s | 11.3 GB |
| the rest, a photo of 12 megapixels | 4 | 11 s | 0.5 GB |
| the rest, a photo of 48 megapixels, jpeg or heic | 4 | 25 s | 1.9 GB |
| the rest, a photo of 200 megapixels | 4 | 47 s | 4.1 GB |

The memory hardly depends on the cores or on how long a video is, so it is what to rely on. The time on the server is
still to be measured. At the 4 core figure the longest 4K video there is, 7 minutes, would take under 5 hours for
both stages. Few are 4K: 45 of 1,647.

**So the server does all of it**, in two containers that are always running (`deploy/README.md`). It has 31 GB, of
which 28 are free:

| | stages | memory, at most | share of the cores when they are busy |
|---|---|---|---|
| quick | preview, view | 2 GB | half that of the site |
| heavy | play, the rest | 16 GB | an eighth of it |

Two, as each takes one task at a time, and a long video would hold up everybody's thumbnails for hours. Another
machine can still take stages 3 and 4 as well, if the server turns out to be too slow: it is the same program.
It makes one size of a video at a time in stage 3: the publisher encodes several at once, which took it 4.5 GB.

The program itself, in its container with 2 GB and 4 threads, same day and desktop, fetching and sending included:

| | preview | view | play |
|---|---|---|---|
| jpeg of 50 or 200 megapixels | 2 s | 2 s | |
| heic, avif, png or webp of about 50 megapixels | 6 s | 3 s | |
| video of a phone, 1080p, 100 MB | 2 s | 1 s | 52 s |

Up to there it never took more than 1.1 GB. That is with `magick` going on in a file once it has used 768 MB
(`imagemagick-policy.xml`), which only the largest photos need.

**Handing out work**

- `media.processing_task`: what it is for, stage, status
  (`waiting`, `claimed`, `done`, `failed`), who has it, lease, attempts, error. Claimed in a database
  function with `FOR UPDATE SKIP LOCKED`, so two processors never get the same one.
  What it is for is an upload, but leave room for a photo of the library, which was never one:
  scanning for faces (5.4) will want those too.
- **Processors ask; nothing calls them.** They need no open port, can be behind a home router, and
  can be switched off at any time. The server's ask every few seconds and are always running, not on
  a timer like the other jobs, or thumbnails would wait for them.
- A processor says which stages it takes, and is only given those. What nobody takes waits, while the app
  says the larger sizes are still to come. Going by the memory each needs as well was dropped: it would have been a
  guess, and the stages already are what decides it.
- **A claim is a lease** of a few minutes, which the processor renews as it goes. A computer that is
  switched off half way loses it, and somebody else gets the task. What it sends after that is
  refused. After three attempts a task has failed, which admins see and can have tried again.
- A processor says which version of the settings below it has, and is given nothing if it is not the
  api's, so that one left behind does not make different files.

**Through the api, and only it**, wherever the processor is:

| | |
|---|---|
| `POST /processing/claims` | the next task for this processor, or nothing |
| `GET /processing/claims/{id}/source` | the original, in parts if asked |
| `PUT /processing/claims/{id}/files/{scale}?offset=` | one result, in chunks as in 5.1. `poster=true` for that of a video. Offset 0 starts it over |
| `POST /processing/claims/{id}/renew`, `/complete`, `/fail` | |
| `GET /processing`, `POST /processing/retry` | for admins: how it is going, and trying again what failed |

- All but the first are about a **claim**, whose id is made anew each time a task is handed out. So
  nothing has to compare who is asking with who has it, and once it is over they all answer 410.
- `/complete` says what the file turned out to be, and every size made, which has to be exactly those
  of the stage (`ScalePlan.ForStage`). `/fail` with `refuse` is for what can not be shown at all: the
  upload is refused and its file deleted, and whoever sent it is told.

- A processor signs in as a machine, as maw-media-ai does to publish faces, with a scope of its own,
  `media:process`, that allows nothing else. It can only read the file of a task it holds. Unlike
  maw-media-ai it needs no user in the database: `MediaIdentityClaimsTransformation` leaves a program
  it does not know alone.
- To let one in: in Auth0, add the permission `media:process` to the api, with the api's identifier in front as
  the others there have (`https://media.mikeandwan.us/media:process`), make a "Machine to Machine"
  application, and allow it that permission and no other.
- All of them go through the gateway, the server's too, and send chunks of 1 MB, which it lets through without a
  location of its own.
- So it has **no database access and no volumes**, only scratch space. That matters because this is
  what opens files from strangers: if one breaks in, there is little there. It is also why the one
  beside the api goes the same way as the others, though it could read the disk.
- The api checks what comes back before it is kept: that it is the sizes asked for, all there, begins
  like an avif or mp4, and is said to be no larger than its scale. It does not decode anything.
- The api mounts `/media-assets` read only but for one folder in it, `uploads/`, where what is uploaded
  goes. The library stays out of its reach. What is on its way is in `uploads/.incoming/{claim id}`, and
  `UploadChecker` clears away what claims that are over left there.

**Making the files**

- **The publisher's scaling and metadata code is a shared library**, `MawMedia.Processing`, used
  by it and by the upload processor. Its settings were tuned by measurement and must not fork. The
  publisher is in this repo for that reason, since 2026-12-31. It stays a command run on the desktop:
  it asks questions, needs sign-ins and RawTherapee, and works on originals the server never has.
- It makes all sizes in one go today, which decodes the whole photo and is why it needs up to 5 GB.
  Split by stage a photo is decoded more than once, which costs seconds, and buys thumbnails that
  do not wait. The small sizes come from a partly decoded jpeg, and are final: by ssimulacra2 they are
  as good (`AvifWriter`).
- **Photos stored on their side**, as many phones do, are turned before they are scaled, since 2026-12-31.
  Before, they showed the right way up, but their boxes were sideways: a `qvg-fill` of 240x320. This goes for the
  publisher as well. None of the 173,000 photos published until then were like that, and those that are
  upright come out the same to the byte.
- Uploaded files are untrusted: detect the type from content, allow a fixed list of
  formats, limit pixels and run time. Stage 1 does this, and nothing else is handed out for a file it refuses.
  Only what is certainly no photo or video is refused, as that deletes it. Whatever could be down to the
  processor is tried again, and it waits longer after each failure in a row, so that a full disk
  does not use up the attempts of everything there is.
- Files go to `/assets/uploads/{year}/{date}/{media id}/{scale}/{slug}.avif`, by the day it was made (5.1). Not the year and
  name of the category as now, since both can be edited; and still ending in the slug, because category
  downloads name the files in the zip from it.
- Start with jpeg, heic, png, webp, avif, mov and mp4. RAW stays with the publisher for now, and
  will probably be wanted here later. There the NEF from the camera is what is backed up, and a DNG made from it, which
  can be made again, is what the sizes are made from. So nothing here should assume that the file kept is the one that
  is shown: `archive` (5.3) above all.

**In the app**

- **Done** in the api: the media row, and its place in the category, are made when stage 1 is done. Files are added to it
  as they come, and `category.modified` moves so that syncing clients fetch them.
  `media.add_category_media` decides whether it shows at once or waits for approval, as for any other
  photo. If the category does not take it any more, it is still theirs, among those in no category.
- What an admin uploads to a category of the library is the library's.
- **Done** in the web app: it manages with sizes missing, and shows the largest there is, and for a video its
  poster, with "still being prepared". It goes by the files a photo or video has: `full` is made last, and
  everything published has it (checked on 2027-01-01, all 174,892), so one without is not complete.
  It asks again by itself, less and less often for what has waited long. A
  category downloaded meanwhile has the largest size there is of each.
- The Android app shows a photo in the largest size it has already, and the poster of a video until it is
  played. Playing one that has no video yet does not say why it fails: still to do there. Nor does
  it ask again about a category it has open.
- **Done**: whoever uploaded sees how far each is. Admins have a screen, Admin > Processing, with what is waiting, what
  failed, to be tried again, and when each processor last asked for work (`media.processor`), or nobody would notice
  that one had stopped. It warns when something waits that no processor still running would take.

### 5.3 Afterwards

- **Search**: **done**, and the api asks for it when stage 1 puts new media in a category too.
  `media.refresh_category_search` rebuilds without making searches wait, and `SearchRefresher`
  calls it some seconds after a category is renamed or its photos change, once for however
  many changes. One still pending when the api stops is left to the nightly timer. So are
  comments, names of people and places, as before.
- **Locations** need nothing: the existing jobs pick up new media.
- **A second copy of originals**: **done**, and to be turned on (`deploy/README.md`). Uploaded originals exist only on
  the server, as the publisher's never do. The job `archive-uploads` sends them to S3 Deep Archive, beside the
  publisher's, every 15 minutes.
  - **Straight from the server**, not by way of the desktop, which would leave one copy for as long as that is off. The
    desktop can have them as well later, and will need them to scan for faces.
  - **Only what is published**: approved if it had to be, and in a category that is no draft
    (`views/media.upload_to_archive.sql`). What is never shown to anybody is not worth keeping twice, and Deep Archive
    charges for 180 days at the least. The app tells the owner of a draft to keep their own copies until then. In a
    category of the library that only admins see it counts as published, as those are meant to be that way.
  - **Only from production**: nowhere else has a bucket, even with a key (`deploy/vars/maw-media.yml`). Running the job
    on dev takes a bucket made for testing, and typing its name.
  - **The database says which file there is which** (`media.media.archive_key`), and nothing is written beside them. Its
    nightly backups are kept away from the server too, so it is not lost with that.
  - **The library's are noted in the same place**, by the publisher, once it has sent them. Those sent before 2027 are
    not noted yet. Each is in the bucket as its `src` file is on the web, without `/assets` and `src`:
    `/assets/2026/hike/src/a.NEF` is `2026/hike/a.NEF`. On the dev restore every one of 174,892 has just one such file,
    so a script can work them out, and check them against a list of what is in the bucket.
  - **What was sent stays**, whatever becomes of the photo or its category. Nobody can take it back from here.
  - **A job of its own, with a key of its own** that can only add, in one folder, and a rule on the bucket that refuses
    to replace anything. The upload processors open files from strangers, so they do not get it. Versioning of the
    bucket would have undone damage rather than prevented it, and kept every file the publisher sends again.
  - A file is hashed again before it is sent, and one that is no longer what was uploaded is not.
  - Admin, Processing says what is not in AWS yet, and warns after a day.
  - What is kept can be another file than the sizes were made from, once RAW is taken (5.2).
- **Faces later**: that runs on the desktop, from the local asset tree, where uploaded originals are not (5.4).

### 5.4 Faces: deferred

The aim is for face scanning and management, today's maw-media-ai, to become part of this
api and its admin screens, with the scanning done on another computer that has a gpu. That
is a project of its own. **Nothing has to be built for it now**, because what it needs is
already here or planned for other reasons:

| it will need | provided by |
|---|---|
| a way for another machine to publish results | the existing `/faces` and `/persons` routes and `face-recognition:publish` scope |
| originals to scan | kept, and synced down (5.3) |
| media whose id and path never change | the path scheme in 5.2 |
| work handed out to a separate machine | the list of work in 5.2: scanning would be another kind of task, for a program of its own, say `MawMedia.FaceScanner`, as it needs a gpu and other tools |
| control over who manages people | another permission |

People other than the admin should then be able to manage faces in the screens there are, and to give
or correct a name. Who may name whom, and whether that waits for approval, is for that project.

One thing to avoid: **the sync must put contributors' originals outside the folder the
scanner walks.** It scans everything beneath its root, so otherwise the photos of Anna's
friends would be scanned by default, before anyone had decided that. With that, uploads
have no faces or names until the later project settles who is asked. It will also have to
settle that this database stops being a copy of people and faces and becomes their home,
which `CLAUDE.md` describes the other way round today.

### 5.5 Importing from other services: later, with a little room left now

What the services allow, by their documentation on 2026-12-27:

| service | through its api | by the person's own export |
|---|---|---|
| Google Photos | only what the person picks, in Google's picker. Files must be fetched within an hour, photos lose their location, videos are re-encoded | Takeout includes Photos, as zip or tgz, with extra details in json files |
| Instagram | professional accounts only; personal ones are not listed as supported | not checked |
| Flickr | works: an older sign-in (OAuth 1.0a), and an original size is among those offered | not checked |

So **uploading an exported archive is the better first importer**: one feature, no
connection to keep working, and for Google it is more complete than the api. Api importers
can follow, one at a time.

**To do now: nothing before phase 6.** Then, when `media.upload` is created:

- **The pipeline must not care where a file came from.** An importer only puts a file in
  `/media-upload` and adds a row; checks, scaling and faces are the same for all.
- Columns `source` (`upload`, `google-photos`, ...) and `source_id`, unique per uploader
  together, so that running an import twice adds nothing twice. The hash cannot do that
  alone, since a re-encoded copy has a different one.
- Column `source_metadata JSONB`: what the service said about the file - date, title,
  description, location - kept as received and **apart from the file's own exif**. A file's
  own values win; these fill gaps. Even with nothing reading it yet, what is not kept at
  import is lost.
- `source` and `source_id` are carried onto the media, so its origin is known later.

These cost a few columns when the table is made, and would be guesswork to fill in after.

**Kept in mind, not built:**

- *Connecting* a service is not *signing in* with it. A Google Photos connection must never
  attach a sign-in or identify anyone, even when both are Google.
- Access tokens for those services would be encrypted, per user, and deleted on
  disconnect. An archive needs none, which is another reason to start there.
- An album becomes a draft category, so nothing imported is visible until it is shared.
- Archives are untrusted: limit unpacked size and count, and ignore paths inside them.
  Importers that download may only contact that service's own addresses.
- Other people's comments and likes are not imported: they did not agree to appear here.

---

## 6. Managing content

Replacing the external review tools, for contributors:

- **Tray** - everything uploaded, with progress and failures, and retry or discard.
- **Arrange** - set name, date, slug and teaser; add, move and remove media; bulk gps with
  the existing tools.
- **Cull** - full screen, keyboard driven keep or reject, with near duplicates side by
  side. Rejected goes to the trash.
- **Share** - choose groups, make one on the spot, or create a link, and see how many
  people that reaches.
  Requests to share with a site group go to an admin's review queue.
- **Approve** - photos others have added to your categories, waiting for a decision (section 4.10).
- **Trash** - 30 days, then purged by a job.

Groups, invitations and links get a screen outside the admin area, since it is
for every contributor.

Trash works by removing the grants and storing them for a restore, so the views again stay
unchanged. A purge has to deal with everything pointing at a media: place covers, faces,
favorites, comments, restrictions, files on disk. Clients that sync also need to be told
about removals, which nothing does today.

---

## 7. Phases

Each one can be released on its own.

| # | phase | contents | done when |
|---|---|---|---|
| 0 | groundwork | **the email match fix in 3.10, released first and alone**; section 9 decisions; reproduce the other section 1 problems and fix 1 and 4; check Auth0 and server capacity | a second account with a known address stays pending; an Android upload over 1 MB works in production |
| 1 | permissions | rename role to group, in the api, web app and publisher too; schema of 3.2; `has_permission`; disabled users; `permissions` on account-status; audit | every test passes with nobody's access changed |
| 2 | user management | no more matching by email, adding a second sign-in, sign-in links; `/access` api, `users:manage` scope, Users, Site groups and Roles screens | you can approve, invite, disable and assign without sql |
| 3 | delegated editing | convert the functions in 3.4; swap `isAdmin` checks in the web app | someone with only `gps:edit` can fix gps and nothing else |
| 4 | owning and sharing | `owner_id`, personal groups, drafts, own groups, invitations, share requests; adding to somebody else's category, and approval (4.10); everything in 4.6; create and edit categories | the story in 4.7 passes as a test, with seeded media in place of uploads, and an unapproved photo shows up in no read by anybody else |
| 5 | view only links | `media.share_link`, `/shared` routes, gateway limit, viewer page, joining, review list | someone signed out can view a category, join to keep access, and be moved to a group; a link stops when it is turned off or reaches its end date |
| 6 | upload and processing | chunked upload, `media.upload`, shared library, tasks and upload processors, archive | a phone video uploaded in the browser plays, its original is archived, and the story works for real |
| 7 | curation | tray, cull, trash and purge, removals for syncing clients | a contributor needs no other tool |
| 8 | bring it together | publisher creates categories through the same functions; Android uploads into a category | there is one way content gets created |

Phases 1 and 2 are the foundation asked for. Phase 3 delivers the gps example, and 4 with
6 the story. Phases 3 and 5 stand alone and can move: links work on the library as soon as
phase 2 is done, if they are wanted sooner, though joining from one
needs phase 4. **Invitations must not go live before the changes in 4.6.** Faces (5.4) and imports
(5.5) come after all of this.

### Order within phase 1

1. **done** - the rename in 3.3, on its own, with every existing test passing. `group.owner_id` and
   ids in the api are part of it, though nothing sets an owner until phase 4: adding them
   later would change the same api twice. Access does not change
2. **done** - the new `role`, `user_role`, `permission`, `role_permission` and `audit_event` tables:
   seed, grants, `deploy.sh` queue, `design.mmd` and the diagrams
3. **done** - new columns on `user`; those on `external_identity` moved to phase 2
4. **done** - `has_permission`, `get_is_admin`, `get_user_state`. Marking the primary admin
   is a statement to run, in 3.2
5. **done** - `UserState`, the claims transformation and `UserStatus`. Cache eviction comes
   with the disable call, in phase 2
6. **done** - an active user requirement on the place cover policy

### Order within phase 2

1. **done** - the `/access` api: users, pending sign-ins, site groups, roles and the audit
2. **done** - the Users, Site groups and Roles screens. They need the `users:manage` scope to
   be added in Auth0 before they can load anything
3. **done** - never matching by email, sign-in links, and adding a second sign-in (3.10)

### Order within phase 4

1. **done** - owners, personal groups and drafts (4.1, 4.2); making a category, and changing
   its name and date. Nobody's access changed: everything there was is in the library
2. **done** - groups people own, and who an owner may share with, review included (4.3, 4.4)
3. **done** - what changes once strangers are let in (4.6), which has to come before the next; and
   telling syncing clients that what they may see has changed (4.8). Android has yet to listen
4. **done** - invitations (4.3)
5. **done** - adding photos to a category, one's own or somebody else's, with approval (4.10),
   and refreshing search when a category or its photos change (5.3)
6. **done** - the screens (3.8), and the story in 4.7 as a test. Left for later: an owner
   removing a comment, taking back a photo of one's own that was approved, and an admin's list
   of the groups people own

### Order within phase 5

1. **done** - making links, changing them, turning them off and listing them, in the api
2. **done** - what a link shows: `media.link_media`, the `/shared` routes and their cookie, and
   the files. The request limit is in maw-gateway, and so is the change of its pod's network,
   without which every visitor has the same address and so shares one limit. Both went to
   production on 2026-12-28
3. **done** - the page somebody with a link sees, at `/shared#token` in the web app and apart
   from everything that signs people in; and the owner's screens: links in a category's Sharing
   card, and all of them under Sharing, Links. Left for later: somebody with `category:share`
   who is no admin can see the library's links there, but has no card to make one in
4. **done** - joining from a link, and moving or removing those who did

### Order within phase 6

1. **done** - one category for each photo, enforced (5.1)
2. **done** - uploading: chunks, `media.upload`, allowances, and how far each is. The gateway needs its
   location for chunks first (maw-gateway, branch `upload-chunks`)
3. the shared library, the list of work, and the upload processor (**done**, and to be
   deployed: `deploy/README.md`): thumbnails show soon after
   uploading, and then photos can be looked at and videos play. Also **done**: moving a photo to
   another category, whoever approves it seeing its original, and what is uploaded for approval
   counting towards the 1000 that may wait while it is no photo yet
4. **done** - the app managing with sizes missing, and the screen for admins
5. **done**, and to be deployed - a second upload processor on the server, for videos and the largest sizes, and
   second copies of originals (5.3)

Not for anybody but admins until all five are in production, as until then there is one copy of what they upload.
Taking the check for that out of `media.create_upload` is then what opens it, and the same in the web app.

### Phase 3

**Done**, in one step: the functions in 3.4, the api and the web app. The matrix test of
section 8 is `WriteAccessTests`, and `DelegatedEditingTests` holds one permission at a time
against the routes. Roles are made on the Roles screen; none is there to begin with but
`admin` and `contributor`. The schema can go out before the api: the old one works
against it, though it lets only admins read some of what these permissions now open.

---

## 8. Testing

- Uploads: the same file twice, under another name, at the same moment, in two categories, and by two
  people; a move and a copy, of a restricted one too; two files
  with one name; names with accents, brackets, slashes and dots; one cut short and carried on.
- **A matrix test**: every write function against each kind of user - admin, owner, holder
  of the permission, holder of a *different* one, plain viewer, pending, disabled. A write
  function missing from the matrix fails the test, so a new one cannot be forgotten.
- One test each for the escalation rules in 3.6 and the sharing table in 4.4.
- Adding a sign-in fails with an old sign-in, a used or expired code, or an account that
  already has a user.
- Taking over a user by email fails: by address, by a second provider, and when disabled.
- The function check described in 3.9.
- Links, with a clock the test controls: no end date, an end date passing, moving and
  removing it, turning off, and that a cookie stops with its link.
- The story in 4.7, and a sweep of every `GET` route as an invited friend, checking that
  nothing from outside their group comes back.
- With photos waiting in a category, every read is compared with the same category without
  them, for a viewer: nothing may differ. The three who may see them do.
- The permission codes in C# and in the seed are compared, so they cannot drift.
- Before and after phase 4, compare results and timings of the read paths on the dev
  restore, as was done for photo restrictions. Personal groups add rows, and
  `user_media` is sensitive.

---

## 9. Decisions

Settled:

- Groups (who sees) and roles (who may do) are separate tables.
- People can own groups and share with them without approval. Owning a category is enough
  to make groups, invite people and make links. Friends they invite cannot invite others.
- People can add photos to a category that is not theirs, which others see only once its
  owner or an admin approves them (4.10).
- Links work until turned off, unless given an end date, and can let the viewer join to
  keep access.
- Admins see everything, drafts included, for now.
- Place covers are for everyone signed in, and are chosen without people in them. Stats
  count what the caller can see.
- Face scanning moves into this api later, on a separate computer (5.4).
- No row level security for now (3.9).
- Email never decides who somebody is (3.10). Stay on Auth0, able to leave (3.11), with
  sign-ins mapped to users here rather than there.
- A photo is in one category at most. The same one elsewhere is a copy, with a life of its own
  (5.1).
- Imports come later; phase 6 leaves room for them (5.5).
- Uploads are processed outside the api, on the server or elsewhere, thumbnails first
  (5.2). The server does all of it, with two processors: 2 GB for thumbnails, and up to 16 GB for videos and the
  largest sizes.

Still needed. The recommendation is what the plan above assumes.

| # | question | recommendation |
|---|---|---|
| 1 | Does sharing with a *site* group need review? | yes, unless they hold `category:publish` |
| 4 | Can several people manage one category? | not at first; add editors per category if asked for |
| 5 | How much may each person upload? | 50 GB, adjustable per user, and at most 20 GB a file (5.1) |
| 6 | Is "let people join" ticked by default on a new link? | no |
| 7 | Can owners let their own groups add photos, without an admin giving each person a role? | yes, a tick per group and category, off by default |

To check, as none of these can be seen from the code:

- **Auth0 sign-up**: is it open to anyone, as invitations need, and what does the plan
  charge as accounts grow?
- **Auth0 scopes**: does every person who signs up receive every scope, or are they assigned? It
  is safe either way once permissions exist, but it decides how `users:manage` is set up.
- **Auth0 sign-in methods**: which are enabled, does anybody have a password there, and is
  anything linking accounts by email?
- **The server**: free disk and cores. It has the memory that 5.2 needs.
