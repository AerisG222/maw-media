# Media Restrictions

Status: **complete.** Known gaps are listed in section 5.
Last updated: 2026-12-27 (stats count only what is seen; roles renamed to groups, and identified by id; `category:share` rather than admins only; owners of a photo)

Lets an admin, or anybody with the `category:share` permission, hide individual photos in a category from some of the groups that
can see the category - "these few are for admin, not friend" - without moving them
into a category of their own.

A group is people who may see the same things. Until 2026-12-27 groups were called roles;
that word is now kept for what somebody may *do* - see section 2 of
[content-management.md](content-management.md).

---

## 1. Semantics

A restriction is a list of groups that may see a media, stored in
`media.media_group`.

- **No rows: the media follows its category.** That is every media until someone
  restricts one.
- **With rows: visible only through those groups**, and only where the group is
  *also* granted the media's category. A restriction narrows a category; it can
  never widen it.
- **Per group, not per user.** A user in both `admin` and `friend` sees a photo
  restricted to `admin`. A per-user deny list would have hidden it from them for
  also being a friend.
- **An allow list, so it fails closed.** A group created later sees no restricted
  photo until it is added.

The rule is applied in exactly one place, `media.user_media`, and every read path
reaches media through it: media, category pages, random media, places, faces and
persons, and the `/assets` file check.

A view only link has no user, so it has a view of its own, `media.link_media`, which shows no
restricted media at all. See `docs/content-management.md`, section 4.9.

## 2. API

All routes require the `media:write` scope, and the `category:share` permission, which
admins always have. The permission is for the library. A photo that belongs to somebody is
theirs and the admins' to restrict, with no permission needed. Anybody else signed in gets `403`.

Somebody who has the permission without being an admin is held to three more rules:

- They can only change, or be told about, what they can see. Anything else is `not_found`
  to them, and is left out of the lists.
- They can only choose the site's own groups, their own, and those a category holding the photo
  is already shared with.
- They cannot hide anything from the admins. The `admin` group stays on a category that has
  it, and is added to a restriction on a photo in one, whatever they send. An admin sees
  everything, so would have no way to notice.

| | |
|---|---|
| `GET /api/v1/groups` | the groups you may choose from, for a picker: `[{"id": "0199…", "name": "admin", "ownerId": null}, ...]` |
| `GET /api/v1/media/{id}/groups` | the media's restriction; `[]` when it has none |
| `PUT /api/v1/media/{id}/groups` | `{"groups": ["0199…"]}` - restrict, replacing any existing list. Answers with the stored list |
| `DELETE /api/v1/media/{id}/groups` | remove the restriction |
| `POST /api/v1/media/bulk-groups` | `{"mediaIds": [...], "groups": [...]}` |
| `POST /api/v1/media/bulk-groups/clear` | `{"mediaIds": [...]}` |
| `GET /api/v1/categories/{id}/restrictions` | the restricted media in one category, with their groups and `isVisibleToYou` - see below |
| `GET /api/v1/media/restricted` | the same across the whole library, optionally `?categoryId=` |

Groups are identified by **id**, in requests and answers alike, because a name is only
unique per owner: `ownerId` is null for a group of the site's own, and
otherwise is the person it belongs to. `GET /groups` is where the names are. Whoever owns a photo keeps seeing it whatever the
list says, through a personal group that no answer mentions
([content-management.md](content-management.md), section 4.2). The list is the whole restriction, not a delta,
so a repeated call is harmless. An empty list is refused rather than read as
"visible to nobody"; use `DELETE` to remove a restriction. The exception is somebody hiding
only photos of their own: they still see them, so it means "only me", and the admins.

### Badging and filtering restricted photos

Media payloads say nothing about restrictions - not even to admins. Restrictions
are rare and few people manage them, so a flag on every media would carry it to
every client, `null` for nearly all of them, and every query returning media
would have to remember to fill it in.

Instead, restrictions have their own call, the way GPS does:
`GET /api/v1/categories/{id}/restrictions` returns **only the restricted media**
in the category - usually none or a few - and the client joins it to the
category's media on `mediaId`. That gives a bulk-edit "restricted photos" filter
and grid badges for two requests per category, not one per photo. Outside a
category view (random, places, persons), fetch `GET /api/v1/media/restricted`
once - it is small - and match locally.

```json
[
  {
    "mediaId": "0199…", "mediaSlug": "img-0042", "mediaType": "photo",
    "categoryId": "0199…", "categoryName": "November", "categoryYear": 2024,
    "categorySlug": "november", "groups": ["0199…"], "isVisibleToYou": false
  }
]
```

### Photos an admin has hidden from themselves

Restrict a photo to groups you are not in - only `friend`, as an admin who is not a
friend - and it drops out of every listing you can make, because visibility
applies to admins too. Both restriction calls still list it for an admin: they read
restrictions directly rather than through your own visibility, and
`isVisibleToYou: false` marks it.

They return metadata only, no files: `/assets` refuses you the files of a photo
you cannot see, so paths would only be refused. To view one, lift or widen its
restriction - `DELETE /api/v1/media/{id}/groups` works on it whether or not you
can see it.

### Refusals

Setting a restriction is **all or nothing**. If any media in the request cannot be
restricted, nothing changes, and the response is a `400` listing every problem:

```json
[
  { "mediaId": "0199…", "reason": "teaser",           "detail": "November" },
  { "mediaId": "0199…", "reason": "group_not_granted", "detail": "demo" },
  { "mediaId": null,    "reason": "unknown_group",     "detail": "0199…" }
]
```

| reason | meaning |
|---|---|
| `unknown_group` | `detail` is the id of a group that does not exist, or is not yours to choose |
| `not_found` | no such media, or none you can see (a single-media `PUT` answers `404` instead) |
| `group_not_granted` | `detail` names a group the media's category does not grant - it could never see the photo |
| `teaser` | the media is the teaser of the category named in `detail`; change the teaser first |
| `place_cover` | the media is the cover of the place named in `detail`; change or clear the cover first |
| `no_groups` / `no_media` | the request named none |

## 2a. Category groups

Who may see a category at all - the level a photo restriction narrows.

| | |
|---|---|
| `GET /api/v1/categories/{id}/groups` | the groups the category is granted to |
| `PUT /api/v1/categories/{id}/groups` | `{"groups": ["0199…", "0199…"]}` - grant exactly these, replacing the rest. Answers with the stored list |

`category:share`, under `media:write`, like the rest of group management, with the same
three rules for anybody but an admin. An admin can always see and fix a category's groups,
even one hidden from them. Groups that stay keep their original grant date.

Changing groups bumps the category's `modified` time, so clients syncing through
`/categories/updates/{date}` pick it up - without that, a user newly granted an
older category would never receive it. A user who *loses* a category simply stops
receiving it in updates; a client that already cached it keeps showing it until
it resyncs from scratch. Its media and files are refused from then on, within the
30 seconds of the server's access cache - except files their browser already holds,
which can outlive the change by up to a week (section 4).

All or nothing, with every problem listed in a `400`, as for photos:

| reason | meaning |
|---|---|
| `unknown_group` | `detail` is the id of a group that does not exist, or is not yours to choose |
| `restriction_depends` | `mediaId` is a restricted photo in this category whose restriction lists `detail`, a group being removed - change that photo's restriction first, or it would name a group that grants nothing |
| `would_hide_from_you` | you are in none of the new groups, so the change would hide the category from you - and unlike a photo, there is no listing to find a hidden category again |
| `no_groups` | an empty list; a category granted to nobody is hidden from everyone |

A missing category answers `404`.

## 3. Routes with a wider audience

A teaser, a place cover and a person's preferred face are each shown to more people
than the media itself, so a restricted media must not reach them:

- **Teaser:** refused both ways. A restricted media cannot be restricted while it is
  a teaser, and `PUT /categories/{id}/teaser` answers `400` for a restricted media.
- **Place cover:** refused both ways. A restricted media is refused as a cover
  *before* its file is published to the public covers directory.
- **Preferred face:** not refused, because it is published from maw-media-ai and
  cannot be changed here. Instead, person and clan listings return a preferred face
  only to callers who can see it, and `null` otherwise. `preferredFaceId` and
  `preferredFaceUrl` were already nullable in the API; clients should show a
  placeholder when they are.

Category tiles' `mediaTypes` are computed from the caller's visible media, so a tile
does not say "video" when its only video is hidden.

## 4. Caching

- **Server:** the `/assets` access cache is keyed per file and lives 30 seconds, so a
  new restriction is enforced within half a minute.
- **Browser:** assets are sent with `Cache-Control: private, max-age=604800`. A user
  who already viewed a photo can keep it in their browser cache for up to a week
  after it is restricted. **Restrict before sharing a category, not after.**

## 5. Known gaps

These reveal *that* hidden media exist - counts and words, never images:

- Category search (`media.category_search`) indexes comments, person names and
  location text from restricted media, so a category can match a term that only
  appears on a hidden photo.

Stats counted them too, until 2026-12-27: they now count only what the caller can see.

A category can never be emptied by restrictions for someone who can see it: its
teaser cannot be restricted, so at least that one media always remains.

## 6. Performance

The rule is shaped to keep `media.user_media` a single, parallel-safe `SELECT`. Two
simpler shapes were measured and rejected; the reasons are recorded in
`views/media.user_media.sql`. Measured against the previous view on the dev
restore: place pages and city pages flat, the asset check +0.3 ms, the face check
+0.6 ms, random media +8-10 ms, and no change between 0 and 50 restricted media.
