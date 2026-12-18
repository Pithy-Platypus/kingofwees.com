# source

The King of Wees app: an ASP.NET Core minimal API that also serves a React SPA, orchestrated locally by Aspire with MongoDB in a container.

## Prerequisites

| Tool | Version used | Notes |
|---|---|---|
| .NET SDK | 11.0.1xx | |
| Aspire CLI | 17.0 | `aspire run`; also supplies the dashboard and the orchestrator (`AspireUseCliBundle`) |
| Bun | 1.4 | Package manager only — Node runs Vite, Vitest and Stryker |
| Node | 22+ | |
| Docker | any recent | Mongo and Azurite (Azure Storage emulator, for photos) containers |

## Run

```sh
cd source
aspire run          # dashboard link prints in the terminal: server, webfrontend, mongo
```

Dev data persists in Docker volumes (Mongo and Azurite). Tests run the AppHost with `PersistData=false`, so they never touch it.

### Seed data (optional)

An empty local database makes `/history`'s charts empty too. With `aspire run` up, copy the `king` connection string from the dashboard's **mongo** resource and run:

```sh
dotnet run source/tools/seed-local.cs -- "mongodb://admin:<password>@localhost:<port>/king?authSource=admin&authMechanism=SCRAM-SHA-256&tls=true"
```

Forty-five days of made-up entries (`tools/README.md`). Localhost only; rerunning replaces only the seeded rows.

### Map center (once per machine)

The map opens on King's street, which stays out of this public repo. Set it in the server's user-secrets (any precision; it's rounded to ~a block):

```sh
cd source
dotnet user-secrets set "King:Map:Center:Latitude"  "<latitude>"  --project KingOfWees.Server
dotnet user-secrets set "King:Map:Center:Longitude" "<longitude>" --project KingOfWees.Server
```

Without it, `/api/king/map` answers 404 and the app works without maps.

### Admin key (optional)

Admin routes (`/api/admin/...`) exist only when a key hash is configured. Make a key and its hash with the server's own hasher, then store **only the hash**:

```sh
cd source
dotnet run tools/new-admin-key.cs                  # prints the key (keep it) and its hash
dotnet user-secrets set "King:Admin:KeyHash" "<hash>" --project KingOfWees.Server
```

Enter the key and your name at `/admin` (the browser keeps both on that device; **Sign out on this device** forgets them); the history page then shows hide buttons under each entry, and `/photos` under each photo; hiding a photo asks why (a reason from a short list, and a note — required for Other). `/admin` itself lists every place with its feedings, **Rename** and tick boxes to **Merge** duplicates, what's hidden — entries, photos (in words only, the picture is never shown again, each with when, by whom and why it was hidden) and posters — with **Show again** / **Show photo again** / **Restore**, and the **Activity** log — every sign-in, wrong key and change, with the typed name (a claim, not proof: the key is shared) and address, kept a year. The API takes the key as `Authorization: Bearer <key>` and the name as `X-Admin-Name` (URL-encoded). A hash that isn't 64 hex characters stops the server starting. Rotating at go-live: `infra/README.md`.

## Test

```sh
cd source
dotnet test                       # store contract (real Mongo), API, validators, Playwright e2e
KING_TEST_MONGO="<connection string>" dotnet test --project tests/KingOfWees.Server.Tests -- --filter-class "KingOfWees.Server.Tests.King.Mongo*"
                                  # the Mongo store contracts against another server (e.g. DocumentDB); test databases are dropped afterwards
cd frontend
bun run lint                      # zero warnings allowed; type-aware (typescript-eslint recommendedTypeChecked, ~3 s) plus the React Compiler rules; test files may read `any` and fake async APIs without awaiting
bun run test                      # Vitest
bun run mutate                    # StrykerJS on the logic files → reports/mutation/mutation.html (run alone; incremental — after a change only the changed files' mutants rerun, minutes; a full run ~3 h)
```

The first e2e run downloads Chromium via Playwright's own installer (no PowerShell needed).

## Projects

| Path | What it is |
|---|---|
| `KingOfWees.AppHost/` | Aspire orchestration: Mongo (+ `king` database), Azurite (+ `photos` blob container), server, Vite frontend (`WithBun`). The server is added by path (`AddDotnetProject`), not by a project reference: building the AppHost alone does not build the server; the solution build and `aspire run` do |
| `KingOfWees.Server/` | Minimal API; every `/api` route nests under one validated group in `Program.cs`, and `/api` JSON leaves brotli- or gzip-compressed when the browser asks (`UseResponseCompression`, JSON types only; `docs/patterns/site-size.md`). `SpaFiles.cs` serves the built SPA: `/assets/` pre-compressed (brotli/gzip from the build) and cached `immutable`, pages `no-cache`, the other unhashed files (`/king/*.jpg`, the icons, `robots.txt`) a day with `stale-while-revalidate`, deep links to `index.html`. `SecurityHeaders.cs` adds the Content-Security-Policy, HSTS, `nosniff`, `Referrer-Policy`, `Cross-Origin-Resource-Policy` and `X-Robots-Tag` to every response, and `Cache-Control: no-store` to every `/api` response that set none (photo files keep their private hour). `Extensions.cs` (Aspire service defaults) sets up OpenTelemetry: only `/api` requests are traced, less the photo files; OTLP to the Aspire dashboard locally, the Azure Monitor exporter when `APPLICATIONINSIGHTS_CONNECTION_STRING` is set (`docs/patterns/telemetry.md`). `King/` holds the domain, Mongo stores (`events`, `spots`, `hiddenReporters`), `HiddenSets` (what every public read leaves out — hidden device keys and hidden entry ids — loaded once per request and passed to each read), `EventViewer` (an entry as shown: its spot and its photo — per request it lists the spots once and asks for each entry's photo once, so a status read is 6 Mongo commands, not 10), `Paging` (cursor pages, the Mongo cursor filter and the two query rules shared by history, photos and the activity log), `BsonTime` (a stored BSON date back to an instant), endpoints, validators, metrics, `GeoPoint` (rounds coordinates); `Admin/` the admin key (hasher, options, authentication handler), the `/api/admin` endpoints (hide, describe, list, restore, rename and merge places, activity) and the audit log (`AdminAudit`, Mongo `adminLog` with a 1-year TTL index the app creates on its first record); `Photos/` photo records (Mongo `photos`, hidden like entries), photo files (`IPhotoBlobStore`, Blob Storage, each with its `ETag` and `Last-Modified`), `PhotoVisibility` (which photos a public read showed visible in the last minute, so their files skip the database; forgotten on every admin hide) and `JpegMetadata` (strips EXIF/XMP and other metadata segments without decoding); `Diagnostics/` `POST /api/client-diagnostics` (what broke in the browser, logged and stored nowhere); `Telemetry/` the span processors — `PersonalDataScrubber` (no addresses, user agents or query strings leave) and `NoiseFilter` (the health check's database ping and unknown `/api` paths never reach the workspace; `IsPhotoFile` names the photo-file paths the trace filter leaves out); `Validation/` the FluentValidation endpoint filter (a refusal is logged once with its route and codes, never the value); `AppVersion.cs` the build's version and `/api/version` |
| `version.sh` | Prints the site's version (`2026.10.18+f349dc1e5d2a`: UTC commit date + commit, `.dirty` with uncommitted changes); the server build, the frontend build and `infra/deploy.sh` all run it — `docs/patterns/versioning.md` |
| `tools/` | Command-line helpers (`new-admin-key.cs`: a new admin key and its hash) — see `tools/README.md` |
| `frontend/` | React + Vite + TypeScript, Tailwind v4 + daisyUI 5 custom `king` theme; `build/precompress.ts` writes a brotli and a gzip copy of each built script and stylesheet |
| `tests/KingOfWees.Server.Tests/` | `StoreTestAppHost` starts the AppHost cut down to the one container a store test needs (Mongo or Azurite). Store contract tests for events, spots, hidden devices and the audit log (Mongo and in-memory doubles; the log's expiry index on Mongo only), photo records and the photo file store (Mongo, Azurite and in-memory doubles), JPEG metadata stripping (synthetic segments and a real JPEG in `TestData/`), API tests (`WebApplicationFactory`), validator and `GeoPoint` unit tests |
| `tests/KingOfWees.E2E/` | Playwright + axe (WCAG 2.2 AA) against the full AppHost. `AppFixture` sets a test map center, a test admin key's hash, high rate limits and MaxMind's test country database (with forwarded addresses trusted, so a page can pose as a GB visitor); `KingFlowTests` (admin flows in `KingFlowTests.Admin.cs`, photo flows in `KingFlowTests.Photos.cs`) is one class so its flows share the database one at a time |

## API

| Method | Route | Notes |
|---|---|---|
| GET | `/api/king/status` | `lastFed`, `lastSeen`, `recent` (10, newest first). `lastSeen` is the newest sighting **or** feeding with `sawKing` — it can be the same event as `lastFed`. Every event carries `spotName` and `location`: a feeding's come from its spot, a sighting's from where it was logged; and `photoId` (its photo while visible, else `null`). `latestPhoto`: the newest visible photo of any kind (same shape as on `/api/king/photos`), for Home's avatar, or `null` |
| GET | `/api/king/history?before=&limit=` | `{ events, next }` — every event newest first (same shape as `recent`), `limit` 1–100 (default 50). `next` is the id to pass as `before` for the older page; `null` on the last page. An unknown `before` is a 400 (`before.unknown`) |
| GET | `/api/king/heat?layer=&days=` | `{ cells: [{ location, count, spotName }] }`, most first. `layer=seen`: one cell per block — sightings with a place plus feedings where King was seen, at their spot (the page then folds blocks near a spot into one place). `layer=fed`: one cell per spot (with its name), every feeding. `days` is 7 or 30, omitted = all time. Entries without a place aren't counted. Codes `layer.invalid`, `days.invalid` |
| GET | `/api/king/habits` | `{ entries: [{ occurredAt, kind, sawKing, foods }], courts: { "7": [{ name, feedings }], "30": […], "all": […] } }` — every visible entry, newest first, the newest 5,000 at most (read projected to those fields plus the nickname), with nothing else about an entry (no name, place, id or photo); `courts` holds, for the last 7 days, the last 30 and all time, the three nicknames with most feedings, ties by name, unnamed feedings hold no seat. One answer for a page view: `/history` fetches it once and switches ranges in the browser (the calendar keeps its five weeks whatever the range). The browser buckets hours and days in the reader's zone |
| POST | `/api/king/feedings` | `{ reporterKey, reporterName?, foods?: ("wet" \| "dry" \| "treats")[], sawKing?, spotId? }` — any food combination, no duplicates; `sawKing` defaults to `true` (false = "I left food out"); `spotId` must name an existing spot |
| POST | `/api/king/sightings` | `{ reporterKey, reporterName?, location?: { latitude, longitude } }` — location rounded to 3 decimals; a half-given location is a 400 |
| GET | `/api/king/spots` | Feeding spots `{ id, name, location }`, oldest first (the client sorts by name) |
| GET | `/api/king/photos?before=&limit=` | `{ photos: [{ id, postedAt, reporterName, event }], next }` — every visible photo newest first; `event` is its entry as in history (with `photoId`), `null` for a shared photo. Paged like history (`limit` 1–100, default 50; `limit.outOfRange`, `before.unknown`) |
| GET | `/api/king/photos/{id}` | One visible photo, shaped as in the list above (its entry, or `null`); 404 for an unknown photo or one hidden in any way. For a link to one photo (`/photos/{id}`), which may be older than the page's first 50 |
| GET | `/api/king/photos/{id}/full`, `/thumb`, `/small` | The JPEG (`Cache-Control: private, max-age=3600`, `nosniff`) with the file's `ETag` and `Last-Modified`; `If-None-Match` / `If-Modified-Since` get a 304 with no body — from the tag remembered at the file's last serving (`PhotoFileTags`), without asking storage. `/small` (192 px, for the 48-pixel pictures beside entries) answers with the thumbnail for a photo that has no small file. 404 for an unknown photo or one hidden in any way (itself, its entry, its device) — a revalidation of a hidden photo too. The photo's visibility is taken from what a public read showed in the last minute (`PhotoVisibility`), so a page's thumbnails cost no database reads; an admin's hide forgets it at once, and a hide made any other way shows within the minute. Not traced (`docs/patterns/telemetry.md`) |
| GET | `/api/king/map` | `{ center: { latitude, longitude } }` from `King:Map:Center`; 404 when not configured |
| GET | `/api/king/posting` | `{ allowed }` — false only for an address known to be outside the US, when `King:Posting:CountryDatabase` is set; Home then shows a message instead of the two buttons |
| POST | `/api/king/spots` | `{ reporterKey, name, location: { latitude, longitude } }` — anyone can add; name ≤ 40, trimmed; location rounded to 3 decimals |
| DELETE | `/api/king/events/{id}` | `X-Reporter-Key` header; same device, within 10 minutes; takes the entry's photo with it |
| POST | `/api/king/events/{id}/photo` | Multipart `photo` (JPEG ≤ 1 MB), `thumbnail` (JPEG ≤ 100 KB) and, optional, `small` (JPEG ≤ 30 KB; codes as the others'); `X-Reporter-Key` header, same device and 10-minute window as DELETE (404 / 409 `undo.expired`). Sightings and feedings where King was seen only (400 `photo.leftOut`); one per entry (409 `photo.exists`). Stored without metadata (EXIF, XMP…). Codes `photo.required`, `photo.tooLarge`, `photo.notJpeg` (same for `thumbnail`); a body over 1.19 MB is a 413. 201 `{ id, postedAt, reporterName, event }` |
| POST | `/api/king/photos` | A shared photo, on no entry (never a sighting): `X-Reporter-Key` header (a `reporterKey` form field doesn't count: 400 `reporterKey.required`); multipart `reporterName?`, `photo`, `thumbnail` as above. 201 with `event: null` |
| DELETE | `/api/king/photos/{id}` | `X-Reporter-Key` header; one's own photo, within 10 minutes of posting; its files go too |
| PATCH | `/api/king/events/{id}` | `{ reporterName }` (null = no name) — renames an entry; same device and 10-minute window as DELETE (404 / 409 `undo.expired`) |
| GET | `/api/admin/check` | 204 with the right `Authorization: Bearer <admin key>`, else 401. Every `/api/admin` route: 404 when no key hash is configured; requests with the right key are never limited; no key or a wrong one: per-IP limit `RateLimiting:AdminPerMinute` (default 10) |
| POST / DELETE | `/api/admin/events/{id}/hide` | Hide one entry from every public read / show it again. 204; unknown id 404 |
| GET | `/api/admin/events/{id}/device` | What hiding that entry's device would hide: `{ entries, spots, reporterName, newestAt }` (name on its newest entry; hidden ones counted too) |
| POST | `/api/admin/events/{id}/hide-device` | Hide every entry and spot from that entry's device, including later posts. Hiding again keeps the first record. Returns the hidden-device view below |
| GET | `/api/admin/hidden-entries` | Entries hidden one by one, newest first, same shape as history events |
| GET | `/api/admin/hidden` | Hidden devices, newest hidden first: `[{ id, hiddenAt, entries, spots, reporterName, newestAt }]` — `id` is the record's own, never the device key |
| DELETE | `/api/admin/hidden/{id}` | Restore a device: everything comes back, including posts made while hidden. 204; unknown id 404 |
| GET | `/api/admin/spots` | Every place, hidden posters' too, oldest first: `[{ id, name, hiddenPoster, feedings }]` — `feedings` counts every feeding there, hidden ones included (all of them move in a merge). Never the device key |
| POST | `/api/admin/spots/rename` | `{ spotId, name }` — rename a place; feedings hold only its id, so the new name shows everywhere at once. Name trimmed, 1–40 characters (`name.required`, `name.tooLong`), not another place's name ignoring case, hidden posters' places included (`name.taken`; its own name in other capitals is fine); unknown place `spotId.unknown`. 204 |
| POST | `/api/admin/spots/merge` | `{ keepId, mergeIds, name? }` — every feeding at the `mergeIds` places (hidden ones too) moves to `keepId`, whose pin stays; the merged places are **deleted, no undo**. `name` renames the kept place: trimmed, 1–40 (`name.required`, `name.tooLong`), not another place's name ignoring case — the merged places' own names don't count (`name.taken`). `keepId.unknown`; `mergeIds.required` (none), `mergeIds.invalid` (repeats or the kept id), `mergeIds.unknown`. Recorded in the activity log. 204 |
| POST / DELETE | `/api/admin/photos/{id}/hide` | Hide one photo from everyone (its entry stays) / show it again. POST takes `{ reason, note }`: `notKing`, `showsPerson`, `rude`, `unlawful` or `other`, the note ≤ 200 characters and required for `other` (400 `reason.required` / `reason.unknown` / `note.required` / `note.tooLong`); stored with the time and the typed name, cleared on show. Never deleted: the files stay. 204; unknown id 404; recorded as `hidePhoto` (with reason and note) / `showPhoto` |
| GET | `/api/admin/hidden-photos` | Photos hidden one by one, newest first, shaped like `/api/king/photos` (each with its entry, or `null`) plus `hidden: { reason, note, at, by }` (`null` for photos hidden before reasons existed). The page lists them in words only |
| GET | `/api/admin/activity?before=&limit=` | The audit log, newest first: `{ records: [{ id, at, action, adminName, address, touched }], next }` — paged like history (`limit` 1–100, default 50; `before.unknown`, `limit.outOfRange`). `action`: `signIn` (a good `/check`), `signInFailed` (a wrong key on any admin route; no key isn't recorded), `hideEntry`, `showEntry`, `hidePoster`, `restorePoster`, `renamePlace`, `mergePlaces`, `hidePhoto`, `showPhoto`. `touched` says what in words — `posterName`, `entries`, `spots`, `entryKind` (for a photo: its entry's kind, `null` for a shared photo), `entryAt`, `placeName`, `newName`, `mergedNames`, `feedings` — never a device key. `adminName` is the `X-Admin-Name` header sent with the key (URL-encoded, trimmed, cut to 40; `null` = no name). `address` is the one the rate limits use. Append-only; the database deletes records after a year |

`GET /api/version` returns `{ server: { version }, frontend: { version } }`: the server's build and the frontend build it serves (`wwwroot/version.json`; `null` in development), both from `version.sh`. Under the read limit.

`POST /api/client-diagnostics` takes `{ kind, message, stack?, path, version? }` from the page when it breaks — `kind` is `error`, `rejection` or `render`; `message` ≤ 500, `stack` ≤ 1,500 (line breaks kept), `path` the page's path only (starts with `/`, no `?` or `#`, ≤ 200), `version` ≤ 64; invisible characters removed as for names (codes `kind.required`, `kind.unknown`, `message.required`, `message.tooLong`, `stack.tooLong`, `path.required`, `path.invalid`, `path.tooLong`, `version.tooLong`). JSON only. Logged as one warning (category `KingOfWees.Server.Diagnostics.ClientDiagnostic`), stored nowhere, 204; open to every country. Limits: per IP `RateLimiting:ClientDiagnosticsPerMinute` (default 10), every visitor together `RateLimiting:ClientDiagnosticsTotalPerMinute` (default 20; read at the first report — a flood from many addresses must not spend the telemetry workspace's daily cap), both 429.

`GET /health` (every check, the database included; `Healthy` 200 / `Unhealthy` 503) and `GET /alive` (the app only) exist in every environment — the readiness and liveness probes. The server won't start if `ConnectionStrings:king` names no database (`…/king?…`).

Text people type for others to see — `reporterName`, place names, the admin's typed name, a hide note — is stored without control and format characters (direction overrides, zero-width spaces; the joiners emoji and some scripts need stay) and trimmed (`Validation/DisplayText.cs`); lengths, `name.required` and `name.taken` count what's left, and a nickname with nothing left is no name.

Any other path serves the SPA (`index.html`) so links like `/about` work; unknown `/api/...` routes stay 404.

Entries an admin has hidden, and everything from a device an admin has hidden (including its later posts and its spots), are left out of every public read: status, history, heat and spots. A feeding at a hidden device's spot stays, without a place.

Writes go through the `CanPost` policy (open today; the switch for invite-only posting) and a per-IP rate limit (`RateLimiting:WritesPerMinute`, default 20). Every other `/api/king` route has a per-IP read limit (`RateLimiting:ReadsPerMinute`, default 120), except the photo files, which have their own (`RateLimiting:PhotoFilesPerMinute`, default 600); over a limit is a 429. At most `RateLimiting:PhotoUploadsAtOnce` photo uploads (default 4) run at once across all visitors; the next is a 429 at once. Request bodies are capped at 64 KB, except photo uploads (413 beyond). With `King:Posting:CountryDatabase` set to an MMDB country file (the image ships DB-IP Country Lite), every write from an address known to be outside the US is a 403 with code `posting.outsideUs`; unknown addresses are allowed; a path that can't be read stops the server starting. Unset (local dev, tests): no check. Behind Container Apps' ingress, set `King:Proxy:TrustForwardedFor=true` so the limits see each visitor's address (the rightmost `X-Forwarded-For` entry) instead of the proxy's; leave it off anywhere the server is reachable directly. Validation errors return codes such as `reporterName.tooLong`, which the frontend translates.

## Troubleshooting

- **Broken `node_modules/.bin` (seen once)** — during Slice 3, `vitest`/`vite` vanished from `node_modules/.bin` while `aspire run` and the e2e AppHost were both up; both start a `bun install` (`webfrontend-installer`), and an earlier run logged `Failed to link @babel/parser: EEXIST`. Cause not confirmed. Fix: `cd source/frontend && bun install --frozen-lockfile`. Avoid running `dotnet test` while `aspire run` is up. Seen again 2026-10-11 with `aspire run` **not** up (`eslint`/`vite` "command not found" from `bun run lint`/`build` while Vitest ran); `bun install --frozen-lockfile` reported "no changes" yet lint and build worked afterwards — so the cause isn't only the two installers.
- **Occasional Vitest timeouts under load** — twice during Slice 3's triage a long App test (normally ~100 ms) passed 5 s while the machine was heavily loaded (load average ~12); three runs on a quiet machine passed. Not root-caused. If it recurs on a quiet machine, look for an await that never settles (e.g. a Leaflet pan animation) before raising the timeout.
- **E2E tests all timing out at 30 s** — seen twice while the AppHost started, cause not found; then on 2026-12-11 and 2026-12-18, cause found: Vite (8.4.0 on; here since 2026-12-11) allows one dev server a project, and the store tests' AppHosts started their own. Fixed — the store tests start one container each (`StoreTestAppHost`), and the E2E fixture fails once, before any test, when its frontend does not answer (`docs/patterns/test-runs.md`). If it fails that way, look for `Found another Vite dev process` in the output: another Vite is up for this folder (`aspire run`, or `bun run dev`).

## Frontend layout

| Path | What it is |
|---|---|
| `src/App.tsx` | Routes (`/`, `/history`, `/photos`, `/about`, `/privacy`, `/admin` — not linked anywhere), the admin key on this device, page titles, screen state (home → feed → logged), loading and error states, footer. Each page loads only what it shows (`loads` table, 2026-11-12): Home the status, the posting check, the map center and the spots; History the map center and the spots; Photos the spots and the posting check; Admin the spots; About and Privacy nothing. The status is fetched afresh each time Home opens (an undo or a share on another page just forgets it), the rest once, the first time a page needs them |
| `src/routing/` | History-API router (`useRoute`, `navigate` — each in-app navigation starts the new page at its top) and `Link` — no router library; `photoPath`, `photoIdFromPath` and `usePhotoId`: one photo's own address, `/photos/{id}`, which is the photos page with its viewer open; `isPlainClick`: the one test for "a tap the page handles" against a modified click the browser keeps (links, photo thumbnails) |
| `src/pages/` | History (one 7 / 30 / All switch for the page (`ChoiceGroup.tsx`) over `HeatMapSection` + `HabitsSection` + `HistoryLog`, paged by day; `HabitsSection` (2026-11-11): five figures from `GET /api/king/habits?days=`, summed in the reader's zone by `src/king/habits.ts` — King's day (feedings and times seen per hour, inline SVG bars with the hours listed in words, Home's map-key dots as the legend), the royal calendar (always the last 35 days, a crown on each fed day, the runs as a sentence), the royal menu (how often each food came with a feeding), content or hungry (the share of the time within 12 hours of a feeding, one bar and a sentence) and the royal court (the server's top three named feeders for the range); this device's own entries of the last 10 minutes get Undo; with an admin key each entry gets `AdminEntryActions`: hide it, its photo, or everything from its poster, asked in place), Photos (`PhotosPage`, loaded on demand: every visible photo newest first, 50 at a time, "Share a photo", Remove on a photo this device shared in the last 10 minutes, and "Hide this photo" with an admin key; tells the app to reload Home's status after a share, removal or hide), `HidePhotoForm.tsx` ("Hide this photo" asked in place with a reason and a note, under a History entry and on `/photos`), `adminMessages.ts` (admin phrases and reason labels the pages share), Admin (`AdminPage`, loaded on demand so visitors never download it: key and name form, places with rename and merge, hidden entries, photos (with their reasons) and posters, restore, the activity log paged with Show older, sign out), About (with this page's and the server's version, for testers) and Privacy pages (both link to this page's exact code on GitHub through `SourceLink`) (`PageShell` gives the back link and focused heading). `LoadState.tsx`: the states every load shares — failed with Try again, loading, empty — then what loaded, through a render function (`src/king/useLoad.ts` is its hook). `PhotoViewer` (2026-10-25): a `<dialog>` over the photos grid showing one photo at a time with Previous and Next, the arrow keys and a sideways swipe, no wrap-around; from a thumbnail the page pushes `/photos/{id}` and replaces it as you move, so the browser's Back closes the viewer; opened by that address it shows the photo among the loaded ones, or alone (`GET /api/king/photos/{id}`) when older than them; past the last loaded photo Next loads the older page; Undo and Hide stay under the thumbnails; a photo whose file doesn't load closes it with "That photo isn’t here any more." `useEntryPhotoViewer.tsx` (2026-12-13): the same viewer over a list of entries — Home's Lately and the history log — through the list's own photos, at the page's own address (one pushed step marked in `history.state`, so Back closes it; opened by a tap only), focus back on the thumbnail last shown or the list's heading; on `/history` Next past the last loaded photo loads older entries (`docs/patterns/photos.md`) |
| `public/` | Served as is at the site's root: King's pictures (`king/`), `robots.txt` (crawlers may read pages, not `/api/`; pages say `noindex`), and the crown icons — `favicon.svg` (the `CrownIcon` path in its Home colours), `favicon-32.png` (for Safari's tabs, which showed a letter with only the `.ico` and SVG), `favicon.ico` (16 + 32 px) and `apple-touch-icon.png` (180 px on the light background; iOS shows transparency as black). After changing `favicon.svg`, remake the other two from `source/frontend`: `rsvg-convert -w 16 -h 16 public/favicon.svg -o /tmp/16.png && rsvg-convert -w 32 -h 32 public/favicon.svg -o /tmp/32.png && magick /tmp/16.png /tmp/32.png public/favicon.ico && cp /tmp/32.png public/favicon-32.png`, and for the Apple icon wrap the path in a 24×24 SVG with a `#f7f4fb` background and the crown scaled to 0.7 about the centre (`transform="translate(3.6 3.6) scale(0.7)"`), then `rsvg-convert -w 180 -h 180` it to `public/apple-touch-icon.png` (Homebrew `librsvg` and `imagemagick`; not build dependencies) |
| `src/diagnostics.ts`, `src/ErrorBoundary.tsx` | When the page breaks: script errors and promises nobody caught (window listeners), and screens that failed to draw (the root's `onCaughtError`, behind `ErrorBoundary`'s "Something went wrong" with Reload) are sent to `/api/client-diagnostics` as a beacon — what broke, the page's path and the build's version, at most 5 a page load, each once |
| `src/site.ts` | Contact email shown on the pages, and `sourceUrl`: this build's commit on GitHub, from its version |
| `src/king/` | `LazyMapView.tsx` (the only way in to `MapView`: Leaflet loads when a map first shows; lint-enforced), screens (home, name question, feed — foods and spot tiles, add a spot, "Where is King?", logged), `useSpotsByName.ts` (spots sorted for the reader's language), `ActivityItem.tsx` (one activity line, shared by Lately and the history log; an entry's photo as a thumbnail linking to the full size, which a plain tap opens in the page's viewer when the page gives it `onOpenPhoto` — Home and the history log do, `/admin` doesn't), API client (rounds every location it sends), `admin.ts` (admin API calls with the key as a `Bearer` header and the typed name beside it, both kept on this device, spotting a pasted hash), `photo.ts` (shrinks a picked photo to the two JPEGs the server takes) and `PhotoSlot.tsx` ("Add a photo", the picked photo, and its upload on the confirmation with Retry), per-device storage (`reporter.ts`: undo key, nickname, last spot; `ownPosts.ts`: this device's entries and shared photos of the last 10 minutes), `UndoOwnPost.tsx` + `ownMessages.ts` (Undo / Remove on one's own post, asked in place, in Lately, the history log and the photo grid), `location.ts` (rounding, geolocation, nearest and closest spot), `heat.ts` (heat levels, folding blocks near a spot into one place, naming places after the spots, feet/miles), `MapView.tsx` (the only Leaflet code; heat circles too; the home map is zoom-only — no dragging, zoom about its center; picking maps keep a pin at the center and report the point under it whenever the map stops moving), time/mood logic, `useLoad.ts` (one load per `useCallback`-stable fetch: `{ data, setData, failed, retry }`, only the latest call's answer lands — the status, heat map, charts, log and photos all load through it), shared messages (incl. photo alt texts: how a photo was added, like its history line) |
| `src/i18n/` | Locale resolution, `LocaleProvider` (sets `<html lang dir>`; waits for a non-default catalog), compiled catalogs — loaded on demand (`loadCatalog`), so the `en-XA` test catalog isn't in every visitor's download |
| `lang/en-US.json` | Extracted source messages with translator descriptions — the file translators receive |

### Adding or changing text

1. Write the message with `defineMessages` beside the component (`id`, `defaultMessage`, `description`). Messages with placeholders declare their value types.
2. Run `bun run i18n` to re-extract `lang/en-US.json` and recompile the `en-XA` pseudo-locale.
3. Check it at `/?locale=en-XA`. The catalog test fails if step 2 was skipped.

## Packages

- .NET versions live only in `Directory.Packages.props` (Central Package Management, with transitive pinning: a `PackageVersion` there also sets the version of that package when it comes in indirectly); shared build settings in `Directory.Build.props` (warnings are errors).
- **Leaflet** (+ `@types/leaflet`) is the one map dependency, used directly in `MapView.tsx` — no `react-leaflet`. Markers are SVG circle markers, so no marker images need bundling. Tiles come from `tile.openstreetmap.org` (disclosed on the Privacy page); e2e tests stub them.
- Bun installs exact versions, refuses releases newer than 7 days (`bunfig.toml`) and runs no dependency install scripts (`"trustedDependencies": []`).
