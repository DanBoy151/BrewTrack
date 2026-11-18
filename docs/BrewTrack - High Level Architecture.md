# BrewTrack - High Level Architecture

Version: 0.3 (round 3 answers applied, no open design questions)
Date: 2026-11-12
Inputs: `Brewtrack - Overview.md` (includes Tap Management) and `BrewTrack - Question Log.md` (answers G1–X7 and V1–V25).

Diagrams use Mermaid and render in Obsidian, GitHub and VS Code.

---

## 1. Purpose and Scope

BrewTrack is a single-user, self-hosted web application for running a home brewery.

- **Part 1 – Spreadsheet replacement:** brew planning calendar, keg management, tap management, competition / Brewer of the Year tracking.
- **Part 2 – Dashboard:** one view of the state of the brewery, fed by Brewfather (first), then KegKing scales and Docmost (phase 2), plus other sources later.

### Out of scope for now
Multi-user, login/authentication, other packaging (bottles), stock/inventory alerts, printable schedules, import of spreadsheet or historic data (fresh start), writing back to Brewfather, offline editing, storing scoresheet files.

---

## 2. Change Log and Resolved Decisions

### 2.1 Changes from v0.1

| Area                  | v0.1                                              | v0.2                                                                                                                                                                                                                                                           |
| --------------------- | ------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Offline               | PWA read cache for when the server is unreachable | The local network is assumed always available. "Offline" means **Brewfather (or the internet) is down**. Handled by cache plus a status banner. The service worker caches only the app shell so the app is installable on phone/tablet. No offline data cache. |
| Authentication        | Optional login                                    | **None.** The app must stay on the LAN (see section 8).                                                                                                                                                                                                        |
| Backend               | C# recommended                                    | **C# / ASP.NET Core confirmed.**                                                                                                                                                                                                                               |
| Competition deadlines | Two offsets back from judging day                 | **Chain anchored on the shipping (drop-off) deadline**: brew-by is 3 weeks before condition-by, which is 3 weeks before shipping. Judging is a separate date, 1–3 weeks after shipping.                                                                        |
| Scoresheets           | Link plus optional upload                         | **Link only** (Google Drive). No file storage.                                                                                                                                                                                                                 |
| Taps                  | Assignment history and a plan                     | One keg per tap at a time. Plan is an **ordered queue per tap with an indicative date**. Locations and tap types are editable lists. Removed taps keep history.                                                                                                |
| Dashboard             | Provisional widgets                               | Widget list accepted for the first version.                                                                                                                                                                                                                    |
| Export                | Export only                                       | **Export and import (restore).** The export format is versioned.                                                                                                                                                                                               |
| Notifications         | Lead time open                                    | **1 week before a deadline, shown once** (persisted, so not repeated).                                                                                                                                                                                         |
| App name              | Alternatives listed                               | **BrewTrack** kept. Suggestions removed.                                                                                                                                                                                                                       |

### 2.2 Decisions confirmed (round 2)

| Ref | Decision |
|-----|----------|
| V1 | Local network always available. Failure mode to design for is Brewfather or the internet being down. |
| V2 | No login. |
| V3 | C# / ASP.NET Core. |
| V4 | **Overlay model.** Overrides show in preference to the Brewfather value, are marked, and are flagged if Brewfather changes the field later. |
| V5 | Brewfather integration is built as a foundation slice just before the first feature that needs it. KegKing and Docmost stay in phase 2. |
| V6 | See section 6.7 (deadline chain). |
| V7 | Scoresheets are links. |
| V8 | One keg per tap at a time, for every tap type. |
| V9 | Queue per tap with an indicative date. |
| V10 | Locations and tap types are editable. Removed taps keep their history. |
| V11 | Dashboard widgets accepted (section 6.8). |
| V12 | Every keg fill is kept as history. |
| V13 | Session undo/redo for calendar edits plus a permanent audit log. |
| V14 | The app may auto-create a `Brew` from a Brewfather batch when that batch is used in a competition entry or keg fill. |
| V15 | A Brew has at most one batch and one recipe tag. |
| V16 | JSON export can be re-imported. |
| V17 | Deadline pop-up 1 week ahead, shown once. |
| V18 | Name stays BrewTrack. |

### 2.3 Earlier findings still in force

| Ref | Finding | Design response |
|-----|---------|-----------------|
| F1 | **"Actual used" ingredients (D3)** depends on what the Brewfather API exposes per batch. Not verified. | A **discovery spike** against your account is the first task of the Brewfather slice. Raw snapshots are stored so the rule can change without re-fetching. |
| F2 | **Brewfather API limits.** The docs state 500 calls per hour per key, with HTTP 429 and `Retry-After`, and **no incremental or modified-since option** (cursor paging only, 50 per page). | Full re-read each cycle (about 12 calls for a typical account, see `BrewTrack - Brewfather Spike Plan.md` section 6), a per-provider call counter and back-off. The spike checks for any change signal. |
| F3 | **AABC** is excluded from Brewer of the Year points (C2). | Per-competition flag `countsTowardBOTY`. Points (3 / 2 / 1) are configuration. |
| F4 | **Brews never planned in the app** still need to be referenced (C6, kegs). | A `Brew` can exist without a fermenter slot and can be created from a Brewfather batch (V14). |

### 2.4 Decisions confirmed (round 3)

| Ref | Decision |
|-----|----------|
| V19 | Import is a **full replace** behind a confirmation step. The app takes an automatic export of the current data first. |
| V20 | **Package-by** is the end of the brew's fermenter block (start week plus duration). No separate field. |
| V21 | A hand-edited deadline is **never recalculated**. A "reset to proposed" action restores the calculated date. |
| V22 | A tap queue item can be a brew that is still fermenting. It is linked to a keg fill once one exists. |
| V23 | A missed or overdue deadline does **not** pop up again. It appears only in the notification list. |
| V24 | When drift is flagged on an override, you choose per field to keep the override or accept Brewfather. Nothing happens automatically. |
| V25 | LAN-only, no login, never port-forwarded. Remote access later would use a VPN. |

There are no open design questions. The remaining unknowns are technical and are resolved by the Brewfather spike (F1, F2) and the KegKing investigation (phase 2).

---

## 3. Accepted Requirements (summary)

| Area | Decisions |
|------|-----------|
| Platform | Self-hosted on a home server, Docker + docker-compose, server-agnostic. Desktop, laptop, tablet and phone. Single user, no login. |
| Tech | Vue.js frontend, PostgreSQL, C# / ASP.NET Core backend. |
| Look and feel | Modern, clean, light and dark toggle. Metric default with imperial switch (stored as metric). Weeks start Monday, ISO week numbers. Name: BrewTrack. |
| Data | Fresh start (no spreadsheet import). JSON export and import. Brewfather is read-only and the source of truth. |
| Integrations | Brewfather in scope now (batches, recipes, inventory, fermentation, notes). KegKing and Docmost in phase 2. More sources expected later. Default refresh every 3 hours (configurable) plus manual refresh. Fall back to cache when a source is down. |
| Notifications | On-screen pop-ups only, 1 week before each deadline, shown once. |
| Brew calendar | Weekly grid, rows are fermenters. One block per brew, snaps to whole weeks, drag and drop. Overlap allowed but warned. Colour picker. Default 12 weeks, switchable to month, quarter, half-year, year. Completed brews stay on the calendar. Undo/redo and history. |
| Fermenters | Name, type, capacity, pressure, temperature-controlled yes/no. Retire without losing history. |
| Kegs | Name, volume, type, notes, loan details (borrower, date out, expected return). 8-week view with a row per keg and a column per week. Cell shows empty, occupied or newly filled. No lifecycle. Batches can be split across kegs or part-fill kegs. Expected-empty is manual, overridden by scale estimate when available. Fill history kept. |
| Taps | 6 taps to start, grouped into editable locations, with editable types (normal, side pour, beer engine, flow control, etc.). One keg per tap. Drag and drop assignment, tap board, ordered queue per tap with an indicative date. Add/remove taps, history kept. |
| Ingredients | Malts, hops, yeast, adjuncts, salts and styles per year and overall. Batches from "Brewing" onwards, year by brew date, actual amounts used. Variants merged with maintainable groupings. Manual overrides. Pie charts for styles and hops by year and overall. |
| Competitions | Competition fields, eligible styles typed by hand, multiple entries per competition, a beer can enter several competitions, entries link to a Brewfather batch. Scoresheets as links (multiple per entry). Medal tally filtered per competition / year / all time. Running BOTY points (G 3, S 2, B 1). Section switchable by year (season = calendar year). Deadlines are proposed from the shipping deadline and editable, and also appear on the brew calendar. Competition and brew calendars viewable separately or combined. |
| Delivery | No deadline. Deliver usable modules as they are completed: brew calendar, then kegs and taps, then competitions, then ingredients, then further integrations. |

---

## 4. System Context

```mermaid
flowchart LR
    User["Brewer<br/>(desktop / tablet / phone on LAN)"]

    subgraph Home["Home server (Docker)"]
        App["BrewTrack"]
    end

    BF["Brewfather<br/>(cloud API)"]
    KK["KegKing scales<br/>(phase 2)"]
    DM["Docmost wiki<br/>(self-hosted, phase 2)"]
    GD["Google Drive<br/>(scoresheet links)"]
    Other["Future sources<br/>(Tilt, Home Assistant, ...)"]

    User -->|HTTP, LAN only| App
    App -->|read-only API, polled| BF
    App -.->|TBD protocol| KK
    App -.->|link / read| DM
    User -.->|opens links| GD
    App -.->|adapter| Other
```

---

## 5. Technology Choices

| Layer         | Choice                                                                      | Notes                                                                           |
| ------------- | --------------------------------------------------------------------------- | ------------------------------------------------------------------------------- |
| Frontend      | **Vue 3 + TypeScript + Vite**, Pinia, Vue Router                            | Installable PWA (manifest plus app-shell service worker) via `vite-plugin-pwa`. |
| UI kit        | Component library with built-in dark mode (for example PrimeVue or Vuetify) | The calendar grids are custom components regardless.                            |
| Charts        | Chart.js or Apache ECharts                                                  | Pie charts now, room for more.                                                  |
| Drag and drop | Pointer-events based (for example `@vueuse` or SortableJS)                  | Must work with touch on tablet and phone.                                       |
| Backend       | **ASP.NET Core (current LTS .NET), C#**                                     | Modular monolith. REST + OpenAPI. Background jobs via hosted services.          |
| Data access   | EF Core + Npgsql, migrations                                                |                                                                                 |
| Database      | **PostgreSQL**                                                              | `jsonb` for raw Brewfather snapshots and settings.                              |
| API contract  | OpenAPI, with a generated TypeScript client                                 | Keeps Vue and the backend in step.                                              |
| Packaging     | Docker images, `docker-compose.yml`                                         | 3 services (see section 9).                                                     |

Why C#: strong typing end to end (with the generated TS client), a mature hosted-service model for the polling scheduler, good Postgres tooling, and one runtime for API and workers.

---

## 6. Logical Architecture

### 6.1 Container view

```mermaid
flowchart TB
    subgraph Browser["Browser (installable PWA)"]
        SPA["Vue 3 SPA<br/>Brew Calendar | Kegs | Taps | Competitions | Ingredients | Dashboard | Settings"]
        SW["Service worker<br/>app shell only"]
    end

    subgraph Server["Docker host"]
        Proxy["web (nginx or Caddy)<br/>serves SPA, proxies /api"]
        API["api (ASP.NET Core)<br/>REST API + background workers"]
        DB[("db<br/>PostgreSQL")]
    end

    BF["Brewfather API"]
    FUT["KegKing / Docmost / others"]

    SPA <--> SW
    SW <-->|HTTP on LAN| Proxy
    Proxy --> API
    API --> DB
    API -->|polled sync| BF
    API -.->|adapters| FUT
```

The API container also runs the sync scheduler, so there is no separate worker container in v1. It can be split out later without changing the design.

### 6.2 Backend modules (modular monolith)

Each module owns its tables and exposes a small internal interface. Modules talk through interfaces and domain events, not by reaching into each other's tables.

| Module | Responsibility |
|--------|----------------|
| **Brews** | `Brew` (the shared beer/batch entity), fermenters, calendar placement, overlap detection, colours. |
| **Kegs** | Keg inventory, fills and fill history, loans, 8-week keg grid, suggestions when a batch reaches conditioning (phase 2 trigger). |
| **Taps** | Locations, tap types, taps, current assignment (one keg per tap), planned queue, tap board. |
| **Competitions** | Competitions, entries, results, scoresheet links, medal tally, BOTY points, deadline proposals. |
| **Ingredients** | Usage aggregation from synced batches, groupings (merging variants), overrides, yearly and overall reports, chart data. |
| **Integrations** | Provider adapters (Brewfather now), sync scheduler, cache, health status, override overlay. |
| **Notifications** | Deadline rules, persisted in-app notifications, shown-once tracking. |
| **Platform** | Settings (units, theme, sync interval, deadline chain, notification lead time, points), audit log and undo, JSON export and import. |

### 6.3 The shared Brew entity (X1)

`Brew` is the spine that links planning, fermentation, kegs, taps and competitions. It is deliberately optional on every side:

- A Brew may have **no Brewfather link** (X2).
- A Brew may have **no fermenter slot** (a beer made before the app, or auto-created from a Brewfather batch, V14).
- A Brew has **at most one batch tag and one recipe tag** (B9, V15). Brewfather data supplements the plan, it never overwrites it.

```mermaid
erDiagram
    FERMENTER ||--o{ BREW : "hosts"
    BREW ||--o{ KEG_FILL : "filled into"
    KEG ||--o{ KEG_FILL : "holds"
    KEG ||--o{ KEG_LOAN : "loaned"
    KEG_FILL ||--o{ TAP_ASSIGNMENT : "served from"
    TAP ||--o{ TAP_ASSIGNMENT : "has (one active)"
    TAP ||--o{ TAP_QUEUE_ITEM : "plans"
    BREW ||--o{ TAP_QUEUE_ITEM : "queued as"
    TAP_LOCATION ||--o{ TAP : "groups"
    TAP_TYPE ||--o{ TAP : "classifies"
    BREW ||--o{ COMPETITION_ENTRY : "entered as"
    COMPETITION ||--o{ COMPETITION_ENTRY : "receives"
    COMPETITION_ENTRY ||--o{ SCORESHEET_LINK : "has"
    BREW }o--o| BF_BATCH : "tagged to"
    BREW }o--o| BF_RECIPE : "tagged to"
    BF_BATCH ||--o{ INGREDIENT_USAGE : "yields"
    INGREDIENT_GROUP ||--o{ INGREDIENT_ALIAS : "merges"
    OVERRIDE }o--|| BF_BATCH : "adjusts"
    NOTIFICATION }o--o| BREW : "about"
    NOTIFICATION }o--o| COMPETITION : "about"
```

Key entities (fields are indicative, not final). Steps 0–2 are defined in detail in `BrewTrack - Data Model.md`, which takes precedence where the two differ (for example, `KegFill` gains a free-text `label`, and a keg fill can be on only one tap at a time):

| Entity | Main fields |
|--------|-------------|
| `Brew` | id, name, style (free text, or from Brewfather), colour, fermenterId?, startWeek, durationWeeks, notes, bfBatchId?, bfRecipeId?, volume |
| `Fermenter` | id, name, type, capacityL, pressureCapable, tempControlled, retiredAt? |
| `Keg` | id, name, volumeL, type, notes, retiredAt? |
| `KegFill` | id, kegId, brewId?, volumeL, filledWeek, expectedEmptyWeek (manual), estimatedEmpty (scale, phase 2), status (planned / filled / emptied) |
| `KegLoan` | id, kegId, borrower, dateOut, expectedReturn, returnedOn? |
| `TapLocation` | id, name, sortOrder |
| `TapType` | id, name (editable list, seeded with normal, side pour, beer engine, flow control) |
| `Tap` | id, name, locationId, typeId, retiredAt? |
| `TapAssignment` | id, tapId, kegFillId, from, to? — **at most one row per tap with `to` null** (partial unique index) |
| `TapQueueItem` | id, tapId, brewId (may still be fermenting), kegFillId? (set once kegged), indicativeDate (or week), sortOrder |
| `Competition` | id, name, year, entryDeadline, shippingDeadline (drop-off), judgingDate, location, fee, maxEntries, shippingNotes, url, eligibleStyles (list), countsTowardBOTY, brewByDate, brewByIsManual, conditionByDate, conditionByIsManual |
| `CompetitionEntry` | id, competitionId, brewId, enteredStyle, score?, placing?, medal? (gold / silver / bronze / none), feedbackNotes |
| `ScoresheetLink` | id, entryId, url, label |
| `IngredientUsage` | batchId, category (malt / hop / yeast / adjunct / salt), name, groupId?, amountG, brewDate |
| `Override` | entityType, entityId, field, value, upstreamValueAtOverride |
| `Notification` | id, kind, subjectType, subjectId, dueDate, createdAt, shownAt? |
| `AuditLog` | timestamp, entity, action, before, after |

All quantities are stored in metric. Conversion to imperial happens in the presentation layer only.

### 6.4 Integration architecture (Part 2 foundation)

A provider-adapter design so KegKing, Docmost and any later source plug in without changes elsewhere.

```mermaid
flowchart LR
    Sched["Sync scheduler<br/>(every 3h, configurable)"] --> Reg["Provider registry"]
    Manual["Manual refresh<br/>(API call)"] --> Reg
    Reg --> BFA["Brewfather adapter"]
    Reg -.-> KKA["KegKing adapter (phase 2)"]
    Reg -.-> DMA["Docmost adapter (phase 2)"]
    BFA --> Raw[("Raw snapshot<br/>jsonb")]
    Raw --> Norm["Normaliser"]
    Norm --> Cache[("Cached domain tables<br/>BF_BATCH, BF_RECIPE, ...")]
    Cache --> Dom["Domain modules"]
    Reg --> Health[("Provider health<br/>last success, last error")]
    Health --> UI["Status banner in UI"]
```

Design rules:

1. **Read-only toward third parties.** No write calls to Brewfather.
2. **Cache first.** The UI only ever reads the local cache. A sync never blocks a page.
3. **Raw plus normalised.** Store the raw response and a normalised copy, so rules (such as "actual used") can change and be re-derived without re-fetching.
4. **Overlay for local edits (V4).** Overrides live in `Override`, never in the cached rows. Read path: `override ?? upstream`. Overridden values are marked in the UI. If the upstream value changes after the override was made, the field is flagged as drifted. You choose per field to keep the override or accept Brewfather, and nothing is changed automatically (V24).
5. **Provider health is a first-class concept.** Each provider reports `healthy / degraded / down`, last success time and last error. The UI shows a banner such as "Brewfather unreachable, showing data from 2 hours ago", and disables only the features that need live data (G2, I8, V1).
6. **Rate limiting and back-off** per provider. Brewfather allows 500 calls per hour per key and documents no incremental sync, so each cycle re-reads the data and skips writes for rows whose content hash is unchanged. The adapter counts calls per rolling hour, refuses a sync that would exceed a configurable share of the limit, and honours `Retry-After`. The Brewfather key is created with **read scopes only**.
7. **Adapter contract** (indicative): `Capabilities`, `SyncAsync(since)`, `HealthAsync()`. KegKing will also stream live volumes, which may need a different mechanism (push or MQTT), so the contract allows both polling and push adapters.
8. **Auto-created Brews (V14).** When a Brewfather batch is chosen for a competition entry or keg fill and no `Brew` is tagged to it, the app creates a `Brew` (no fermenter slot, name and style from the batch) and tags it.

### 6.5 Calendar architecture

The brew calendar, keg grid and competition calendar are all "rows × ISO weeks" grids, so they share one component.

- A **`WeekGrid`** component takes rows, a week range (12 weeks default; month, quarter, half-year, year) and a set of **layers**.
- Layers: *Brews* (blocks in fermenter rows), *Competition deadlines* (brew-by, condition-by, shipping, entry, judging, shown as markers), *Kegs* (cells per keg per week).
- The user can show layers **separately or combined** (C9).
- Dragging snaps to whole weeks. Resizing changes duration. Overlaps are allowed and highlighted with an on-screen warning (B5).
- Editing goes through commands (move, resize, add, remove) that feed the undo stack and audit log.
- ISO week-years are handled at the date boundary (for example, 2026-12-28 is in ISO week 53 of 2026, and 2027-01-01 is still ISO week 53 of 2026). Calendar logic uses a single ISO-week helper.

### 6.6 Ingredient aggregation

1. A sync pulls Brewfather batches.
2. Batches with status **Brewing or later** are included (D1). Year is taken from **brew date** (D2).
3. Ingredient lines are normalised into `IngredientUsage` using **actual amounts used** where the API provides them (D3, to be confirmed by the spike, F1).
4. Names are mapped through `IngredientAlias → IngredientGroup` to merge variants (for example "Citra" and "Citra (US)"). Unmapped names appear in a "needs grouping" list so you can maintain the groups (D4).
5. Reports (per year and overall) are database queries over `IngredientUsage` with overrides applied. Styles come straight from Brewfather's style field (D8).
6. Charts: styles and hops, by year and overall.

### 6.7 Competition logic

- **BOTY points:** gold 3, silver 2, bronze 1, summed over entries in competitions where `countsTowardBOTY` is true, for the selected year. Points are stored as configuration.
- **Medal tally:** filter by competition, year or all time. A "placed" result counts the same as any other medal result in the tally (C11).
- **Deadline chain (V6).** The **shipping (drop-off) deadline is the anchor**:

  ```
  brew by  ──3 wks──▶  condition by  ──3 wks──▶  SHIP / DROP-OFF  ──1–3 wks──▶  judging
  ```

  `conditionByDate = shippingDeadline − conditionLeadWeeks` and `brewByDate = conditionByDate − brewLeadWeeks`. Both settings default to 3 (so brew-by is 6 weeks before shipping). They are proposed when the competition is created or the shipping deadline changes. Each date can be edited by hand, after which it is never recalculated (V21). Each date has an `isManual` flag and a "reset to proposed" action. Entry deadline and judging date are typed in. Judging is not used in the calculation.
- All five dates (brew-by, condition-by, entry, shipping, judging) appear as markers on the brew calendar (C8).
- Year switching applies to this section only (C10).

### 6.8 Dashboard (Part 2)

The dashboard is a read-only composition of widgets from the other modules. It does not duplicate data. Everything not editable elsewhere stays read-only (I10). First widgets (accepted):

- Provider status (Brewfather up or down, last sync, "refresh now").
- This week and next 4 weeks on the brew calendar.
- Tap board (what is on each tap, and what is next).
- Kegs: empty soon, loaned out and overdue.
- Upcoming competition deadlines and BOTY points for the year.
- Current Brewfather batches (status, fermentation summary).

### 6.9 Notifications

A rule evaluator runs on a schedule and on relevant changes. For each deadline it creates one persisted `Notification` row when the deadline is within the **lead time (default 7 days, configurable)**. Deadline kinds: brew-by, condition-by, package-by (end of the brew's fermenter block, V20), competition entry deadline, shipping deadline, keg loan return date.

- The pop-up appears **once**. When shown, `shownAt` is set and it does not reappear (V17).
- A deadline that passes unacknowledged does not pop up again. It stays in the notification list (V23).
- Persistence means a deadline that came within range while the app was closed is shown the next time you open it.
- A simple notification list keeps the history so a dismissed pop-up can still be found.
- If a deadline date is edited, a new notification is created for the new date.
- No email or push in v1 (B10, C12).

---

## 7. Frontend Structure

```
src/
  app/            shell, router, theme (light/dark), settings, connectivity banner
  shared/         WeekGrid, ColourPicker, UnitDisplay (metric/imperial), ISO-week helpers,
                  undo stack, notification host, API client (generated)
  features/
    brews/        calendar, brew editor, fermenter management
    kegs/         keg list, 8-week grid, loans, fill history
    taps/         tap board, tap/location/type management, queue
    competitions/ competitions list, entries, results, medal tally, BOTY, year switch
    ingredients/  yearly/overall tables, grouping manager, pie charts
    dashboard/    widget composition
    integrations/ provider status, sync controls
    settings/     units, theme, sync interval, deadline chain, notification lead time, export/import
```

- **Responsive:** the calendar grids scroll horizontally on small screens with a sticky row header.
- **Theming:** CSS custom properties with light and dark palettes, a toggle, and a default that follows the system setting.
- **Units:** values are always metric from the API. A `UnitDisplay` component and composable convert for display.
- **Connectivity:** the banner reports Brewfather (or other provider) status from the API. If the browser cannot reach the server at all, it shows a simple "cannot reach BrewTrack" screen. There is no offline data cache or offline editing.

---

## 8. Cross-Cutting Concerns

| Concern | Approach |
|---------|----------|
| Configuration | `Settings` table plus environment variables for secrets: units, theme default, sync interval, deadline chain, notification lead time, BOTY points. |
| Secrets | Brewfather user ID and API key supplied via environment or Docker secret, used server-side only, never sent to the browser. |
| Access control | **No login (V2).** Because the app holds a Brewfather key and has no authentication, it must only be reachable on the home LAN. Do not port-forward it. If remote access is ever wanted, use a VPN or a reverse proxy that adds authentication. |
| Audit and undo | Command-based edits write to `AuditLog` (permanent). The session undo/redo stack replays inverse commands for calendar edits (V13). |
| Export and import | `GET /api/export` returns a versioned JSON document of all local data. `POST /api/import` restores from it as a **full replace** (V19): the UI asks for confirmation, the API takes an automatic export of the current data first, then replaces everything in one transaction (all or nothing). Cached Brewfather data is not part of the export because it re-syncs. |
| Backup | Nightly `pg_dump` to a mounted volume (recommended). JSON export is the portable copy. |
| Time | Server stores UTC instants. Planning data uses week values stored as Monday dates, with ISO week numbers derived (see `BrewTrack - Data Model.md`). Display time zone is configurable. |
| Observability | Structured logs, a `/health` endpoint, and provider health in the UI. |
| Testing | Unit tests for date/week, overlap, deadline chain, points, queue/tap constraints and aggregation logic. Contract tests for adapters using recorded Brewfather responses. Export/import round-trip test. A few end-to-end tests for drag and drop. |

---

## 9. Deployment

Three containers on one compose network. Server-agnostic, with no host-specific paths beyond volumes.

```yaml
# sketch only
services:
  db:
    image: postgres:16
    volumes: [ "pgdata:/var/lib/postgresql/data" ]
    environment: [ POSTGRES_DB, POSTGRES_USER, POSTGRES_PASSWORD ]
  api:
    image: brewtrack-api
    depends_on: [ db ]
    environment: [ ConnectionStrings__Default, BREWFATHER_USER_ID, BREWFATHER_API_KEY, ... ]
  web:
    image: brewtrack-web      # nginx/Caddy serving the SPA and proxying /api
    depends_on: [ api ]
    ports: [ "8080:80" ]
volumes: { pgdata: {} }
```

Database migrations run on API start. A single `.env` file configures a new deployment.

---

## 10. Delivery Roadmap

Follows the agreed order (X4), with the Brewfather integration pulled forward (V5). Each step is a usable release.

| Step | Deliverable | Notes |
|------|-------------|-------|
| 0 | Foundation: repo, compose stack, API and SPA skeleton, theme, settings, ISO-week and units helpers, audit/undo framework, **versioned export/import** | No user features yet. |
| 1 | **Brew calendar and fermenters** | First spreadsheet replacement. Drag and drop, overlap warnings, undo, range switch. |
| 2 | **Kegs and Taps** | Keg grid, fill history, loans, tap board, tap queue. Manual data only. |
| 3 | **Brewfather integration** (spike, then sync and cache) | Provider framework, health banner, overlay. Brew tagging to batch and recipe. Auto-create Brew from batch. |
| 4 | **Competitions / BOTY** | Entries link to Brewfather batches. Deadline chain and markers on the brew calendar. In-app notifications. |
| 5 | **Ingredient dashboard** | Aggregation, groupings, overrides, pie charts. |
| 6 | **Home dashboard** | Widget composition. |
| 7 (phase 2) | KegKing, Docmost, other sources | Live volumes feed the keg estimate and tap board. Brewfather "Conditioning" triggers a keg suggestion that you confirm. |

Notifications ship incrementally with the features that create them. JSON export and import are available from step 0/1, and the export schema grows with each module.

---

## 11. Risks and Open Technical Points

| Risk | Impact | Mitigation |
|------|--------|-----------|
| Brewfather API does not expose "actual used" amounts the way D3 assumes | Ingredient report accuracy | Spike early. Raw snapshot storage allows re-derivation. Fall back to recipe amounts with the override mechanism. |
| Brewfather rate limits or API changes (limit is 500 calls per hour and can change without notice) | Stale data | Call counter, back-off on 429, cache fallback, health banner, unknown fields ignored. |
| KegKing data access is unknown | Phase 2 scope | Adapter contract allows polling or push. Investigate separately as agreed. |
| Drag and drop on touch devices | Poor mobile experience | Choose a pointer-events library, test on a tablet early. Provide an edit dialog as a non-drag alternative. |
| Overlay conflicts (local override vs changed upstream) | Confusing numbers | Mark overrides visibly, record upstream value at override time, flag drift. |
| Scope creep from "future" links | Delays | Keep the optional `Brew` link design now, build automations only in step 7. |
| No authentication on a LAN app that holds an API key | Exposure if the port is ever opened to the internet | Document LAN-only, bind to the LAN interface, recommend VPN for remote access. |
| Export/import schema drift as modules are added | Restores that fail or lose data | Version the export, write an import migration per version, round-trip test in CI. |

---

## 12. Next Design Steps

No requirement questions are open. Suggested next documents, in order:

1. ~~**Domain data model** for steps 0–2~~ — drafted in `BrewTrack - Data Model.md` (v0.1). Later modules are defined when their step starts.
2. ~~**Brew calendar UI design**~~ — drafted in `BrewTrack - Brew Calendar UI Design.md` (v0.1). It adds one setting, `calendar.default_duration_weeks` (default 3), to the data model's `setting` defaults.
3. ~~**API outline** for steps 0–2~~ — drafted in `BrewTrack - API Outline.md` (v0.1). It adds a `command` column to `audit_log` and lets planned keg fills be hard-deleted (both noted in the data model).
4. ~~**Brewfather spike plan**~~ — drafted in `BrewTrack - Brewfather Spike Plan.md` (v0.1). It needs input from you before it can run (its section 12).
5. **Repository and delivery setup**: solution layout, Docker compose, CI, test approach.
