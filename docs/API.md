# The API contract (OpenAPI)

The API describes itself in an OpenAPI 3.1 document. That document is the **contract**: the web app's TypeScript client is generated from it, and the iOS and Android clients will be too.

| What | Where |
|---|---|
| The document, committed | `api/openapi.json` |
| The document, served | `/openapi/v1.json` on every copy (local, QA, prod) |
| Interactive docs page (**Swagger UI**) | `/docs` on **local and QA only** (`ApiDocs:Enabled`; decisions 2026-10-31 and 2026-11-01). Locally: http://localhost:5080/docs. every operation has *Try it out* on; for calls that need sign-in see below |
| How it's built | `api/MyPoGoCompanion.Api/OpenApi/`: title and description, the bearer scheme, which operations need a token, responses in order, string enums, and an example for every request and response type, plus one per error status (`OpenApiExamples.cs`) |

## Trying signed-in calls on the docs page

Swagger UI can't do the Google sign-in itself (Google sends people back to the web app, which swaps the code for our tokens). Instead, on QA or locally:

1. Sign in on the web app (same copy: QA web app for the QA API, local for local).
2. Profile menu → **Copy API token** (only on QA and local copies, never in production). It copies the current access token, refreshed first if it's nearly out.
3. On `/docs`, press **Authorize**, paste it and press *Authorize*. Calls with a lock now send it, for up to 15 minutes; copy a new one after that.

Don't use `POST /auth/refresh` on the docs page with the web app's refresh token: a refresh token works once, so the web app's copy would then count as reused and that sign-in ends.

## Live data

These public endpoints accept an optional `timeZone` query parameter, for example `Europe/Lisbon`. UTC is the default. Player-local times keep their in-game wall clock, while global schedules show the same instant in the requested zone. Returned times include their offsets. Starts are inclusive and known ends are exclusive.

| Endpoint | Response |
|---|---|
| `GET /raids` | `now` and `next` lists, with boss form, tier, Shadow and shiny flags, and 100% catch CP at levels 20 and 25 (weather boosted). |
| `GET /max-battles` | `now` and `next` lists, with stars, Gigantamax and shiny flags. |
| `GET /events?date=2026-11-07&days=7` | Events overlapping the requested days, including featured Pokémon, bonuses and exclusive moves. The default is today in the requested zone and a single day. Request up to 31 days at once. Events with an unknown end are listed on their starting day. |
| `GET /events/{id}` | One published event by ID with its local schedule, featured Pokémon, bonuses, exclusive move stats, wild catch CP references and event Field Research. Returns 404 for missing or removed events. |
| `GET /events/{id}/copies` | Signed-in player’s copies in the featured and exclusive-move Pokémon families. Returns private advice based on the stored collection, PvP keeper ranges and evolution paths. Transfer suggestions require a matching duplicate and exclude protected copies. |
| `GET /eggs` | Current hatch entries by egg kind and rarity, with shiny availability and 100% CP at level 20. |
| `GET /research` | Current Field Research tasks with their Pokémon rewards, shiny availability and 100% CP at level 15. |

Raid CP uses the encounter form. For Mega and Primal raids that's the base form. Fusion raids for Necrozma or Kyurem, and Crowned Zacian or Zamazenta raids, also yield a different form. A CP is null when the game data needed to calculate it is missing. [Necrozma](https://pokemongo.com/news/into-the-wild-2025) · [Kyurem](https://pokemongo.com/news/fusion-adventure-effects-kyurem) · [Zacian and Zamazenta](https://pokemongo.com/news/adventure-effects-crowned-zacian-zamazenta)

Current feeds use the known schedule where available. Raid and Max Battle rotations with no known end, and egg or research entries without a dated event window, use the latest successful research run or an admin fix. Removed entries are hidden and historical records are retained. Use `GET /freshness` for the out-of-date warning.

## First collection import

From **Collection → Upload Poke Genie CSV**, choose an export and select **Import collection**. The report shows saved copies and rows that need attention. Leave the page and reopen progress or the report from Collection.

| Endpoint | Response |
|---|---|
| `POST /collection/imports` | Accepts the UTF-8 CSV as a raw `text/csv` body. Returns 202 and the report URL. The limit is 5 MiB and 20,000 data rows. |
| `POST /collection/imports/{id}/retry` | Submits the original CSV for the latest partial report. Adds only recovered rows and returns 202 with a separate report URL. |
| `GET /collection/imports/latest` | The account's most recent import, or 404. |
| `GET /collection/imports/{id}` | Progress, final counts and reasons for unrecognised rows. Returns 404 when the report is absent or belongs to another account. |

The parser expects English Poke Genie column names. It accepts comma or semicolon delimiters, both known Pokédex number headers (`Pokemon Number` and `Pokemon`), ISO or US-formatted catch dates, and dot or comma decimals for level. When the export gives a range, the stored level is the minimum. A row with missing IVs or an unrecognised form, costume or move appears in the report. Identical rows count as separate Pokémon.

The original CSV is held in memory during processing. The account's collection and row report are saved together. If a process stops before saving, the upload expires after ten minutes and can be retried. A first import that matches zero rows can also be retried. The first-import endpoint returns 409 while an import is active or after a successful import.

For a partial import, choose **Collection → Import report → Retry skipped rows** and select the original, unchanged CSV. Saved Pokémon and previous reports are preserved. The new report shows the total saved from that export and any rows still skipped. New reports can verify the original upload by its SHA-256 fingerprint. Older reports use the stored skipped-row positions, names, forms and CP, plus a comparison with all saved Pokémon and their duplicate counts. Older reports lack a file fingerprint and do not contain every skipped-row field, so this check cannot establish byte-for-byte equality.

Versioned synthetic test files are in [tests/fixtures/poke-genie/v1](../tests/fixtures/poke-genie/v1/README.md). Compatibility with real exports still needs anonymised samples.

## Re-uploading a collection

From **Collection → Upload new export**, choose the new Poke Genie CSV and preview the changes. A preview with skipped rows cannot be applied. To apply a complete preview, select the same file and choose **Replace collection**. Previewing or leaving the page before confirmation preserves the collection. A preview expires after one hour or when another import changes the collection.

| Endpoint | Response |
|---|---|
| `POST /collection/imports/replacement` | Accepts a CSV and returns 202 with a preview report URL. The report includes counts for new, gone and changed copies. |
| `POST /collection/imports/{id}/replace` | Accepts the same CSV as the preview and returns 202 for application. The worker rechecks the preview and saves the collection and change history in one transaction. |
| `GET /collection/imports/{id}/changes` | Returns the saved additions, removals and changes for a completed import owned by the caller. |

The diff pairs identical copies one for one, including duplicates. A unique combination of family, IVs and catch date can match a changed copy of the same form or a reachable forward evolution. Ambiguous copies appear as additions and removals. **All changes** shows the saved result, with links back to the earlier import reports.

## Reading the collection

`GET /collection` lists up to 50 copies per page for the signed-in account. The response includes total and matched counts. Use `q` for species, form, nickname or Pokédex number, `page` for the one-based page, and `sort` for `caught`, `cp`, `ivs`, `level` or `rank`. `shiny=true`, `lucky=true` and `shadow=true` can be combined. `GET /collection/{id}` returns one copy for the owner. These responses use `Cache-Control: no-store`.

PvP shows final-evolution spreads whose stat product reaches 98% of the best for the form. For branching evolutions, it chooses the strongest share for each league. Rank sorting uses the best visible rank across the three leagues. Raid percentage uses the copy's level, IVs, and same-type fast and charged moves against the tier list's level-40 perfect-IV benchmark. A positive optional `Mega Level` (1–3) in the CSV enables an estimate for an eligible Mega or Primal. Older exports and copies with no readiness information are scored in their saved form. An unavailable calculation has no rating.

To test locally, sign into a disposable development account and import [the synthetic Collection fixture](../tests/fixtures/poke-genie/v1/collection-list.csv). Return to **Collection**, check that both Gible copies appear, search for **Sandstorm**, sort by **Best league rank**, and combine **Shiny** and **Lucky**. Clear those filters and try **Shadow**. Open Garchomp to view the saved copy's IVs, league target and moves. **Import report** and **Upload new export** remain available.

## Collection privacy and scale verification

Collection lists, saved copies, import reports, and change history require the owner's account. A signed-in account gets a 404 for another account's copy or report ID. Event copy advice selects copies belonging to the signed-in user. Private responses use `Cache-Control: no-store`.

The database cascades user deletion to collection copies, import reports, unrecognised rows and change history. The integration test uses the existing database cascade on a synthetic account, revokes access through the deleted refresh token, and checks that a second account retains its collection. The self-service deletion screen and API are planned in E24-F05.

To rerun the local PostgreSQL checks, run the integration project against its disposable Docker database. The test generates 5,000 synthetic rows from the seeded catalogue and records the time to complete the upload, fetch a regular page, and fetch rank-sorted pages. It asserts full import, correct pagination and stable rank order. The recorded durations are observations for this local setup.

In the Codex Cloud development run on PostgreSQL 17, all 5,000 rows from 91 seeded default forms (442,286 bytes, including move columns) imported in 10.6 s. The first and last regular pages took 89 ms and 67 ms, and three rank-sorted requests took 451–869 ms. From the desktop Chromium Collection screen, upload to visible report took 10.8 s, opening the list took 2.3 s, and changing to rank sort took 2.0 s. A second session at a phone viewport could see its own collection. The first account's copy and report were withheld from that session, and its data remained available after deletion of the first account.

Rank sorting loads the moves for the returned page after ranking the matching copies. It still evaluates all matching copies. The run used one uploader and a 91-form catalogue, with no shared-environment or concurrent-user load measurement.

```sh
dotnet test --project tests/MyPoGoCompanion.IntegrationTests -c Release --filter-class '*CollectionPrivacyAndScaleTests' --output Detailed
```

For optional local owner testing, open Collection in two separate disposable account sessions. Import [the synthetic Collection fixture](../tests/fixtures/poke-genie/v1/collection-list.csv) into the first account. Check the list and open an individual copy and its import report. Open those same links in the second session and verify that the first account's data is absent. Run the integration command above to verify deletion and 5,000-row scale.

## Raid boss rotations

**Battle → Raids** uses `GET /raids` with the device's IANA time zone. Now and Coming up use the API's rotation windows. The Mega filter includes Legendary Mega raids. The Shadow filter selects Shadow bosses across tiers. The selected tier is part of the URL.

Each C1 card shows the fought form's weaknesses and the API's normal and weather-boosted perfect CP for the catch form. Dates are shown in the device's local time. A shared end date appears above the current group when every visible current boss ends together. The event pill opens its calendar event when present. Boss links open C2 with the exact rotation ID, so a boss in two rotations keeps its selected tier and schedule.

To try the Sprint 9 flow locally, open **Battle**, inspect **Now** and **Coming up**, switch between **Mega**, **Shadow**, and **All**, and check each card's weakness, CP, and schedule. Use the Battle switcher to open Tier lists and Teams, then return to Raids. The browser spec uses synthetic rotations so its dates and results stay reproducible. Optional owner QA feedback is tracked in #359.

## Raid boss page

**Battle → Raids → a boss** opens C2. On phone, use **Counters**, **Yours**, **Boss** and **Catch**. On desktop, best counters are on the left, with your counters, the boss and the catch checker on the right.

- `GET /raids/bosses/{boss}` uses the fought form and tier for ranking and applies the same encounter-form mapping as C1 for catch CP. The path is the form ID with `_shadow` for a Shadow raid. An optional `rotation` selects the exact published rotation. Form-only links select an active rotation first, followed by the nearest upcoming rotation or most recent past rotation. `timeZone` controls local schedule times.
- `fast` and `charged` are optional IDs from `estimatedMoves`. The rotation feed has no confirmed boss move list. The estimate uses regular catalogue moves with raid stats and averages them for each omitted slot. Elite TM and Legacy moves are excluded from the boss estimate and remain available on attacker movesets.
- `GET /raids/bosses/{boss}/owned` accepts the same parameters and reads only the signed-in account's saved copies. It uses each copy's saved level, IVs, fast move and best equipped charged move for the selected matchup. Unlocked Mega and Primal options compete for one slot, and a copy appears once even when it can Mega Evolve. Separate copies of the same form can both appear. Rows with insufficient move or level data are excluded from the ranking.
- Catch uses level 20 and weather-boosted level 25. For standard raids the API provides a 10/10/10 floor, and the checker uses that floor to find every matching spread at the selected level. Shadow raids retain both perfect CPs. Their IV checker is unavailable while the encounter IV floor is unverified. Combat uses the fought form even when the encounter uses a different form.

For optional owner review (#371), open a Mega rotation from Battle. Under **Boss**, verify the move warnings and weaknesses. Pick fast and charged attacks in **Counters** and check that the ranking and survival times respond. Under **Yours**, sign into a disposable test account and import a synthetic fixture with known levels, IVs and moves. Compare the saved moves and score ordering, including two copies of the same form and a Mega-ready copy. Under **Catch**, check the encounter form, its normal and boosted perfect CP, and an entered CP below the displayed floor. Run the browser spec `tests/ui/specs/raid-boss-page.spec.ts` for the four local phone and desktop light/dark combinations.

## Changing the API

1. Change the endpoint. Describe it as you go: `.WithName("OperationId")` (the operation's name in the document, the docs page and the future mobile clients), `.WithSummary(...)`, `.ProducesProblem(status)` for every error it can answer, XML comments (`<summary>`, `<param>`) on request and response records (they become field descriptions).
2. Add an example for any new request or response type in `OpenApiExamples.cs`.
3. **Build the API in Debug** (`dotnet build`, or run it): the build rewrites `api/openapi.json`. Commit it with the change.
4. Add the new operation to `RealResponses_MatchTheDocument_ForEveryOperation` in `tests/MyPoGoCompanion.IntegrationTests/OpenApiTests.cs`, which fails until every operation is called.

Release builds (CI, the Docker image) don't touch the file; `dotnet build -c Release -p:UpdateOpenApi=true` writes it on purpose.

## The web app's client

Generated with **openapi-typescript** (types only) and called with **openapi-fetch**, with TanStack Query hooks from **openapi-react-query** (owner, 2026-11-01).

| What | Where |
|---|---|
| The types, generated and committed | `web/src/api/generated/schema.ts` (`npm run api:generate` in `web/`; not linted, formatted or counted for coverage) |
| The client | `web/src/api/client.ts`: `api.GET('/me')`, `api.PUT('/me/language', { body })`; in components `$api.useQuery('get', '/health')` and `$api.useMutation('put', '/me/language')`. Paths, parameters, bodies and answers are checked by the type check. `dataOrThrow()` turns a refusal into an `ApiError` with the problem's `detail` and its reference (the start of the problem's `traceId`, to find it in Application Insights: `docs/OBSERVABILITY.md`). `Schemas['MeResponse']` names a type |
| The access token | added by a middleware (`bearerToken`) while signed in, to every call except the four token endpoints (`/auth/google/client`, `/auth/google`, `/auth/refresh`, `/auth/sign-out`); a unit test checks this against the document's `security` |

After changing the API: build it (step 3 above), then `npm run api:generate` in `web/` and commit both files; a type error then shows every place in the web app the change affects.

`openapi-typescript` declares TypeScript 5 as a peer; `web/package.json` points it at the TypeScript 6 API package with an `overrides` entry (see `web/README.md`, "two versions side by side").

## What checks it

| Check | Fails when |
|---|---|
| `build-and-unit` → *Contract check — the committed OpenAPI document matches the API* | `api/openapi.json` isn't what the code produces (forgot to rebuild and commit) |
| `build-and-unit` → *Contract check — the generated API client matches the OpenAPI document* | `web/src/api/generated/` isn't what `api/openapi.json` generates (forgot `npm run api:generate`) |
| `build-and-unit` → web type check | the web app calls the API in a way the document doesn't allow (wrong path, parameter, body or answer field) |
| `integration` → `OpenApiTests` | the served document isn't the committed one; an object type has no example; an operation that needs a token doesn't say so or doesn't list 401; a real answer (status, content type, required fields) isn't what the document says; an operation is never called; the docs page shows when switched off |
| Smoke test (QA and prod deploys) | `/openapi/v1.json` isn't served |

## Errors

Every error is a problem details body (`application/problem+json`, RFC 9457) with a `detail` written for people, also for 401, 403, 404 and 429 (the status-code pages add one when the endpoint sends none).
