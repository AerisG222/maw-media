# Landmarks

Status: **phases 1-4 of 6 done** (schema, worker, api, client); phase 5's api and screen are built, the review on dev still to do. Decisions in section 9
Last updated: 2026-12-27 (`place:edit` rather than admins only for the types)

Name the statues, monuments and buildings near where a photograph was taken, and
let a reader open a short overview of each - the Where card's answer to "what is
that?" The Google reverse geocode already stored in `media.point_of_interest`
cannot do this: it describes the *address* (a park, an island, the nearest bus
stop), not what stands near the point.

---

## 1. Trial (2026-12-20)

Wikipedia geosearch (250 m) plus each hit's Wikidata types, for 20 spots from
public outings (London, Brooklyn, Provincetown, Bar Harbor, Franklin Park Zoo),
each of which already had a Google POI. Scripts and output were kept out of the
repo (`/tmp/poi-trial*`, not persisted).

| spot | Google POI | Wikipedia, in part |
|---|---|---|
| Westminster | Great Britain | Big Ben, Boadicea and Her Daughters, New Palace Yard, Jubilee Fountain |
| near Pudding Lane | Great Britain | Monument to the Great Fire of London, four churches |
| Provincetown | Cape Cod | Pilgrim Monument, Historic District, First Universalist Church |
| DUMBO | Long Island | Jane's Carousel, Empire Stores, Eagle Warehouse |
| Franklin Park Zoo | Japanese Bird World | the zoo, or nothing |

- 16 of 20 spots had hits; dense ones hit the 10 result cap.
- Noise is identifiable by Wikidata type: stations, businesses, organizations,
  historical bodies, and one *event* (a ship's collision with Brooklyn Bridge).
- Things without an article - zoo exhibits, small plaques - are absent. That is
  the cost of a source that always has an overview to show.
- Anonymous requests were rate limited after a handful (HTTP 429 with
  `retry-after` of 20-35 s). Wikimedia's policy wants contact details in the
  `User-Agent`; we will send `maw-media/<version>
  (+https://github.com/AerisG222/maw-media)`.

## 2. Sources

- **Wikipedia geosearch** (`en.wikipedia.org/w/api.php`,
  `generator=geosearch&prop=coordinates|pageprops&ppprop=wikibase_item`) - the
  articles with coordinates near a point, each with its Wikidata id.
- **Wikidata** (`wbgetentities`, up to 50 ids per call) - each item's types
  (`P31`), and for a type never seen before, its label and superclasses (`P279`).
- **Wikipedia page summary** (`/api/rest_v1/page/summary/{title}`) - the overview:
  extract, thumbnail, article url. Fetched on demand, never stored (section 6).

Not chosen: Google Places (paid per call, and its terms allow keeping only the
place id), OpenStreetMap (best for small unnamed things but rarely has an
overview to show - a possible later addition for that gap).

## 3. Design

### Cells, not locations

There are 16,068 locations but only 3,648 distinct cells at three decimal places
(about 110 m by 80 m in New England). The lookup is per **cell**: one geosearch
from the cell's centre with a radius of 320 m - the 250 m we show plus the
furthest a location can be from its cell's centre - so every location in a cell
is answered from the one call. A new upload in a cell already looked up costs
nothing.

Each landmark's own coordinate is stored, so distance and bearing are worked
out per *location* in SQL rather than per cell.

### Which types are shown

**Shown unless hidden** - a deny list, the same approach as the `'% Station'`
filter on Google's points of interest, rather than an allow list that would
quietly drop every type nobody thought of. Things that turn out not to add
much are hidden as they are noticed.

A landmark's classes are its `P31` values, rows in `media.landmark_class`. A
class is hidden when it, one of its parents, or one of its grandparents (`P279`)
is on the deny list, `media.landmark_hidden_class`; `media.landmark_class_hidden`
is the one definition of that. A landmark is hidden only when **every** class it
has is hidden (`media.landmark_shown`).

**Two levels, and no further.** Walking the whole superclass tree was tried
first, on the trial's 71 classes, and fails completely: Wikidata's upper classes
are tangled enough that building, monument, sculpture, park and square all reach
*occurrence* and *organization* within six levels, so every landmark would be
hidden. Within two levels the noise and the landmarks separate cleanly.

**Every class, not any.** Landmarks often carry a business-like class beside the
one that matters: the Criterion Theatre in Bar Harbor is a movie theater (a
business) *and* a theatre building.

The deny list (`seed/media.landmark_hidden_class.sql`), verified on Wikidata and
checked against all 71 trial landmarks on 2026-12-20 - it hides 15, all noise,
and keeps every statue, monument, church, museum, park and building:

| hidden class | justified by |
|---|---|
| business `Q4830453` | London Marriott Hotel County Hall |
| company `Q783794` | Ben & Bill's Chocolate Emporium |
| restaurant `Q11707` | The River Café (Brooklyn), Lobster Pot, Juliana's Pizza |
| restaurant chain `Q18534542` | Grimaldi's Pizzeria |
| hotel `Q27686` | Tower Hotel, London; Balance Rock Inn |
| occurrence `Q1190554` | Cuauhtémoc-Brooklyn Bridge collision |
| railway station `Q55488`, metro station `Q928830` | Westminster tube station, Fulton Ferry station |
| legislative house `Q10553309` | House of Commons of the United Kingdom |
| government organization `Q2659904` | National Lottery Heritage Fund |

Deliberately absent: **organization** `Q43229`, which sits within two levels of
museum, aquarium and library and hid the Abbe Museum, the Heralds' Museum, the
London Dungeon and the Sea Life aquarium. Things the trial kept that might yet
prove to be noise - pubs, post offices, neighbourhoods, a test facility - are left
to the review in phase 5.

An admin can flip any class either way (`media.set_landmark_class_hidden`), and
refetching the class never undoes it.

### Gone, whatever else it is (added 2026-12-21)

The dev library showed things long gone listed as standing: Wyld's Great Globe
(1851-62), the Alhambra Theatre, the Royal Panopticon. Wikidata records no end
date for most of them, so `landmark_existed` cannot rule them out - but it does
class them: *destroyed building or structure*, *former theater*, *former
hospital*, all within Wikidata's "former" tree (*former entity* > *former
geographical object* > *former building or structure*).

`media.landmark_gone_class` (seeded) lists those roots, matched two levels up
like the deny list (`media.landmark_class_gone`). Two differences from it, both
deliberate:

- **any one class is enough.** The Alhambra is a theatre building *and* a
  destroyed building, and the first must not outvote the second;
- **only for a landmark with no end date.** The World Trade Center towers are
  destroyed buildings with an end date of 2001, and a photograph from 1995 must
  still name them - the date check decides those. Of the 104 dev landmarks the
  gone classes catch, 47 have an end date.

There is no admin override: whether something still stands is not a matter of
taste. On the Soho photograph it removed four (72 to 68); across dev, 57.

### As of when the photograph was taken

Wikipedia's geosearch has no sense of time - it answers with the articles that
have coordinates *now*, which includes things since demolished (their articles
stay) and things built since. Wikidata often says when something existed, and
those claims come back in the same `wbgetentities` call the worker already makes
for types, so this costs no extra requests:

| began | ended |
|---|---|
| inception `P571`, opening date `P1619` - the earliest of them | dissolved / demolished `P576`, closure date `P3999` - the earliest of them |

Each is stored with its precision (year, month, day; a decade or century for old
things), and the read compares them with when the photograph was taken -
`media.created`, which is the capture time (see `media.get_category_media`). A
landmark is left out for one photograph when:

- the *earliest* it could have begun is after the photograph - the London Eye
  (inception 1998) is not nearby in a 1997 photo; or
- the *latest* it could have ended is before the photograph.

Anything without a date is shown, and a date only as precise as a year counts
the whole year either way, so a doubtful case is never hidden.

How far this gets, from twelve trial items checked 2026-12-20:

- **beginnings are common** - six of the twelve: Big Ben 1843, Pilgrim Monument
  1910, London Eye 1998 (opened 1999-12-31), Jubilee Fountain 1977, Dome of
  Discovery 1951;
- **endings are rare** - the only one was an organization, which is hidden
  anyway. The Dome of Discovery - per its article, a temporary exhibition building
  for the 1951 Festival of Britain - has no end date, so it would still be offered
  beside a 2023 photo. Hiding its type (`temporary structure`) or
  noticing it in the type review is the fallback until Wikidata catches up.

Not chosen: reading each article as it stood on the photograph's date (the
revisions api). That gives what the *article* said then, not what stood there -
an older revision is usually just a shorter article about the same thing - and it
would cost a request per photograph date instead of per cell.

The overview text is always today's article, which describes a demolished
building in the past tense - right for a reader looking back at an old photo.

### Freshness

Articles move and appear. A cell is looked up again after `RefreshAfterDays`
(365), but only when there is nothing new to look up - refreshing never delays a
new upload.

## 4. Schema (`src/db-postgres/`)

Built in phase 1; tests in `tests/MawMedia.Services.Tests/LandmarkTests.cs`.

| object | what |
|---|---|
| `tables/media.landmark.sql` | `wikidata_id TEXT` pk (`Q...`), `title`, `latitude`, `longitude`, `began` / `began_precision`, `ended` / `ended_precision` (nullable), `updated` |
| `tables/media.landmark_class.sql` | `wikidata_id` pk, `label`, `parents TEXT[]` (null until fetched), `fetched`, `hidden_override` and who set it |
| `tables/media.landmark_landmark_class.sql` | (landmark, class) - a landmark's `P31` values |
| `tables/media.landmark_hidden_class.sql` + `seed/` | the deny list |
| `tables/media.landmark_cell.sql` | (`cell_latitude NUMERIC(5,3)`, `cell_longitude NUMERIC(6,3)`) pk, `looked_up`, `attempts`, `next_attempt`, `error` - the queue's memory |
| `tables/media.landmark_cell_landmark.sql` | (cell, landmark) - what one lookup returned |
| `views/media.landmark_class_hidden.sql`, `views/media.landmark_shown.sql` | the type rule (section 3) |
| `funcs/media.distance_meters.sql`, `funcs/media.bearing_degrees.sql` | haversine and initial bearing - the schema had no distance helper |
| `funcs/media.landmark_existed.sql` | the as-of-capture rule (section 3) |
| `funcs/media.get_landmark_cells_to_lookup.sql` | the batch (below) |
| `funcs/media.set_landmark_cell_result.sql` | one cell's landmarks and their classes, in one transaction (payload parsed by `media.landmark_payload`) |
| `funcs/media.set_landmark_cell_failure.sql` | a failed lookup and its backoff |
| `funcs/media.get_landmark_classes_to_fetch.sql` / `set_landmark_classes.sql` | classes to fetch from Wikidata - a landmark's own, then their parents, never further - and what was found |
| `funcs/media.set_landmark_class_hidden.sql` | an admin's override |
| `media.point_of_interest` | unchanged - the geocode still writes it and search still indexes it; it is only no longer *shown* (section 7) |
| `funcs/media.get_media_landmarks.sql` | the read - phase 3 (section 6) |

Every writer is admin only, but for `set_landmark_class_hidden`, which needs `place:edit`, and returns the usual integer status, like
`media.set_point_of_interest`. The tables are their own area in `design.mmd`.

### The batch

`media.get_landmark_cells_to_lookup(_user_id, _limit, _refresh_after)` works the cells out from
`media.media_location` - no separate queue to keep in step - and returns, in order:

1. cells never looked up;
2. failed cells whose `next_attempt` has passed (backoff doubles per attempt,
   capped at a week, so one bad cell cannot block the queue);
3. only when both are empty, cells older than `RefreshAfterDays`.

Within a tier the order is unspecified (decided 2026-12-20). Every cell is one
request however much was photographed there, and most-photographed-first would
have put home at the top of Wikimedia's request log for no real gain - the whole
backfill takes about a day.

A cell with no hits is recorded like any other - an empty answer is still an
answer, and must not be asked again. On the dev restore (2026-12-20) the batch
finds 3,648 cells and takes about 60 ms.

## 5. The worker - `src/MawMedia.Jobs.Landmarks/`

A job, not part of the api: `MawMedia.Jobs landmarks` (`src/MawMedia.Jobs/`) runs
one pass and exits. In deploys it runs from the `maw-media-jobs` image, in the
api's pod, by `maw-media-landmarks.timer` - hourly, and only where
`landmarks_enabled` says (`deploy/vars/maw-media.yml`: prod). The timer is the
on / off switch and the poll interval both, so a job can be paused with
`systemctl --user stop maw-media-landmarks.timer` and a pass run by hand with
`systemctl --user start maw-media-landmarks.service`. On dev,
`tools/jobs-dev-run.sh landmarks` runs a pass against the dev database. Location
correction runs the same way.

- one pass asks for a batch and works through it until it has spent
  `MaxRequestsPerRun` requests, then stops. What is left is picked up on the next
  pass, so the backlog **drains over time within a fixed hourly budget** instead
  of in one burst. A pass that fails outright exits 1, which systemd shows as a
  failed unit; the next one tries again;
- `PerRequestDelayInMillis` between every request to either Wikimedia host;
- **HTTP 429 ends the pass** - log the `retry-after` and leave the rest to the
  next pass. No in-pass waiting and no Polly retry on 429: backing off is the
  whole point of the budget;
- **a failed request also ends the pass** (network, timeout, a 5xx). It says
  nothing about the cell, so marking the cell failed would only push a good cell
  into backoff - and the next cell would most likely fail the same way. The
  interrupted cell is not marked, so it leads the next batch;
- **a response that arrived but cannot be used** (an api error inside a 200,
  json of the wrong shape) marks *that cell* failed, with backoff, and the pass
  moves on;
- each pass fetches classes first: `media.get_landmark_classes_to_fetch` names
  the ones not fetched yet, 50 to a request. They are cheap and they decide
  whether landmarks already recorded are shown, so they never wait behind new
  cells. A class wikidata no longer has is recorded with no label or parents, so
  it is not asked for every pass;
- then cells: one geosearch, then one `wbgetentities` per 50 of its landmarks
  for their classes and dates, then the classes it brought in that are new to
  the database (and their parents). Until a class is fetched its landmarks are
  shown whatever the class, and the type review can only name it by its id, so
  a cell is not finished until they are - usually two requests for a cell in a
  new area, none once the area's classes are known. A cell in progress is
  finished, classes included, even if that takes the pass a few requests past
  its budget.

`LandmarkConfig`, section `"Landmarks"` (`src/MawMedia.Jobs/appsettings.json`):

| setting | default | note |
|---|---|---|
| `MaxRequestsPerRun` | 300 | about 150 cells an hour; the backfill drains in about a day |
| `PerRequestDelayInMillis` | 2000 | |
| `SearchRadiusInMeters` | 320 | see "Cells" |
| `RefreshAfterDays` | 365 | |
| `UserAgent` | `maw-media/{version} (+https://github.com/AerisG222/maw-media)` | `WikimediaUserAgent`; the api's summary client reads the same `Landmarks:UserAgent` |
| `UserId` | - | falls back to `LocationCorrection:UserId`, so turning this on needs no new secret |

The Wikimedia client (`WikimediaClient`) is a typed `HttpClient` with the
`User-Agent` set once and a 30 second timeout, and deliberately no resilience
handler. Its date rules: year- and month-precise dates are stored as the first of
the year or month; dates before year 1 or past 9999 are dropped; of several
inception / opening (or demolition / closure) statements the earliest wins, and
deprecated statements are ignored.

Tests (`WikimediaClientTests`, `LandmarkUpdaterTests`) replay responses recorded
from the live apis around the Pilgrim Monument in Provincetown
(`tests/MawMedia.Services.Tests/wikimedia/`, trimmed to the claims read) - no
live calls in tests.

## 6. Api

| route | scope | what |
|---|---|---|
| `GET /media/{id}/landmarks` | `MediaReader` | `[{ id, title, distanceMeters, bearingDegrees }]`, nearest first. Empty, not 404, for a media the caller cannot see, one with no location, and one whose cell is not looked up yet - the media route tells those apart. |
| `GET /landmarks/{id}/summary` | `MediaReader` | the Wikipedia overview: `{ title, description, extract, thumbnailUrl, articleUrl }`. 404 unless the landmark is listed on a media the caller can see, or when Wikipedia has no such article; 502 when Wikipedia fails. |
| `GET /landmarks/types` | `LocationWrite`, `place:edit` | every type a landmark carries, most common first: `{ id, label, landmarkCount, hidden, hiddenByRule, hiddenOverride, gone }`. 403 without the permission. |
| `PUT /landmarks/types/{id}` | `LocationWrite`, `place:edit` | `{ hidden: true \| false \| null }` - hide, show whatever the deny list says, or hand back to it. 204; 404 for an unknown type; 403 without the permission. |

**One rule for what a media shows**: `views/media.media_landmark.sql` - the
landmarks of the media's cell within 250 m of its own coordinate, not hidden by
type, and standing on the day it was taken (override aware, through
`media.media_location`). `media.get_media_landmarks` lists from it and
`media.get_landmark_title` checks against it, so a summary is reachable exactly
when its landmark is listed on a media the caller can see. Measured on dev
(2026-12-21): about 4 ms for a media's list, under 10 ms for the title check.

The summary is fetched by the api (`WikipediaSummaryClient`, from the REST
`page/summary` endpoint), not the browser:

- the client's CSP allows Wikipedia in neither `connect-src` nor `img-src`, and
  proxying keeps it that way for the text;
- the title comes from `media.landmark`, never from the request, so this is not
  an open proxy; the id must look like a wikidata id (`Q` and digits) before the
  database is asked;
- it is cached in `HybridCache` for a week, per landmark - access is checked
  before the cache, every time. A missing article is cached like any answer; a
  failure is not, so the next click retries. No resilience handler: a reader is
  waiting, with a 10 second timeout.

The thumbnail is the one thing the browser loads from Wikimedia. The summary api
serves it from **`https://thumb.wikimedia.org`** (checked 2026-12-21; the plan had
assumed `upload.wikimedia.org`), so that is what the client's `img-src` needs in
the prod and staging nginx confs.

## 7. Client (maw-photos-solid)

- The Where card's "Nearby" lists landmarks, nearest first, three shown and the
  rest behind "more". It replaces Google's points of interest there rather than
  sitting beside them: in the trial those were "Great Britain", "Long Island",
  "Cape Cod" and "Mount Desert Island" - broader than the place chain the card
  already shows, so they add nothing next to real landmarks.
- Each one expands in place to the overview: thumbnail, extract, and "Read more on
  Wikipedia" - which is also the CC BY-SA attribution the extract needs.
- The summary is fetched when expanded, not prefetched: most readers never open
  one, and each costs the api a cache miss at most.
- A media's landmarks are refetched with its places after a gps override (the
  same `refetchMovedMedia` path).

**Seen on dev (2026-12-21)**, on a 2023 photo in Soho: 72 landmarks within
250 m. The list, "more", and an opened overview (the Charlie Chaplin statue,
thumbnail from `thumb.wikimedia.org`) all work. Two things it showed for the
later phases:

- **Nearest first is not interesting first** in a dense area: the top three
  were a club, a pub and a street, with the statue fifth. Phase 5's type review
  (pubs, clubs, streets) and phase 6's camera direction are the levers.
- **Things long gone are listed** - Wyld's Great Globe (1851-62), the Alhambra
  Theatre, SegaWorld London - because Wikidata records no end date for them, and
  `landmark_existed` can only rule out what it is told. Candidates for phase 5:
  hiding *destroyed building or structure* (44 landmarks on dev) and *former*
  classes, or reading `P5817` (state of use) in the worker.

## 8. Phases

| # | what | done when |
|---|---|---|
| 1 | schema, `distance_meters`, batch and result functions, tests | **done 2026-12-20** |
| 2 | the worker and its config | replayed responses in tests, and a pass against the live api on dev (189 cells, 1,352 landmarks, no failures) - **done 2026-12-21** |
| 3 | `/media/{id}/landmarks` and the summary proxy | route tests for access, override and the not-an-open-proxy rule - **done 2026-12-21** |
| 4 | the Where card | component tests; seen in the browser on a Soho photo - **done 2026-12-21** (maw-photos-solid `landmark-data`) |
| 5 | admin type decisions (routes, then a small screen) | the types on dev have been reviewed once and the noise hidden - routes, the gone rule and the screen (admin > Landmarks) **done 2026-12-21**; the review on dev next |
| 6 | compass direction: rank what was in front of the camera first | see below |

**Compass direction (phase 6).** 9,583 of 92,972 located media record
`GPSImgDirection`. Where present, landmarks within about 45 degrees of it sort
first. Most of those record magnetic north (`GPSImgDirectionRef = M`), so the
local declination has to be applied before comparing with the stored true
bearing - about 14 degrees in Massachusetts, close to 0 in London.

## 9. Decisions (2026-12-20)

- **Google points of interest are not shown.** They are largely redundant with
  the place chain (section 7). The table stays for the geocode and for search.
- **English Wikipedia only.** Macao and Hong Kong may find more in `zh`; not
  pursued for now.
- **Types are shown unless hidden** (section 3), pruned as noise is noticed.
- **The `User-Agent` keeps its contact, and no area is excluded.** Every cell's
  coordinates go to Wikimedia, home included, and the contact names the repo. An
  anonymous `User-Agent` would buy no privacy - the requests come from a self
  hosted ip that already places them (Wikipedia's own response set a `GeoIP`
  cookie naming the town) - and would get the strictest limits. What was given up
  instead is any ordering by how much was photographed (section 4, "The batch").
- **Landmarks are matched to when the photo was taken** where Wikidata dates them
  (section 3); undated ones are shown.
