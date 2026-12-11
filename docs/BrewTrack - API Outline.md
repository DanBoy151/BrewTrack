# BrewTrack - API Outline

Version: 0.1 (draft for review)
Date: 2026-11-12
Scope: **Steps 0–2** of the roadmap (platform, brews and fermenters, kegs, taps). Competitions, Brewfather, ingredients and the home dashboard get their endpoints when their step starts (section 11).
Inputs: `BrewTrack - Data Model.md`, `BrewTrack - Brew Calendar UI Design.md`, `BrewTrack - High Level Architecture.md`.

---

## 1. Principles

| Principle | Consequence |
|-----------|-------------|
| One Vue client, same origin | The web container serves the SPA and proxies `/api`. No CORS, no API versioning in the path (`/api`), changes are additive. |
| Every edit is a command | Each mutating request is one transaction that validates, applies, writes `audit_log` and returns warnings. This is what undo, history and the audit log are built on. |
| Warn, never block (B5, K4) | Overlaps and similar conditions come back as **warnings** on a successful response. Only real integrity rules (section 7.3 of the data model) return errors. |
| Server owns the rules | ISO week labels, overlap detection, keg grid cells, deadline maths and colour assignment are computed on the server and returned ready to render, so the client has no second copy of the logic. |
| Metric and UTC | Quantities are litres and grams. Timestamps are ISO 8601 UTC. Week values are plain dates that are Mondays. |
| Typed end to end | The API is described by an OpenAPI document generated from the code. The TypeScript client types are generated from it, so a contract change fails the frontend build. |
| No auth (V2) | The API assumes a trusted LAN. It must not be exposed to the internet. |

---

## 2. Conventions

### 2.1 Format

- JSON, `camelCase` property names, UTF-8.
- Identifiers are UUID strings.
- **Weeks:** `"2026-11-23"` (a Monday). Anything else is a `400` with code `NOT_A_MONDAY`.
- **Dates:** `"2026-11-23"`. **Instants:** `"2026-11-12T09:30:00Z"`.
- Enumerations are lower-case strings (`"planned"`, `"filled"`, `"emptied"`).
- Unknown request properties are rejected (`400`), so typos do not silently do nothing.
- Derived values (`endWeek`, `effectiveEmpty`, `overdue`) are returned but are never accepted in a request.

### 2.2 Reads and writes

- **Reads** return the resource or a list as plain JSON.
- **Writes** return an envelope:

```json
{
  "commandId": "0190a1b2-7c3d-7e4f-8a5b-6c7d8e9f0a1b",
  "data": { },
  "warnings": [
    {
      "code": "BREW_OVERLAP",
      "message": "Pale Ale overlaps Saison in Bucket A (W48).",
      "entityType": "brew",
      "entityId": "…",
      "relatedIds": ["…"]
    }
  ]
}
```

`data` is the changed resource, or for multi-row commands an object naming each changed collection. `warnings` is always present, usually empty.

### 2.3 Concurrency (decision A1)

Every resource that can be edited carries an opaque `version` string (derived from the Postgres `xmin`). Requests that change an **existing** row must include the `version` they last read. A mismatch returns `409` with code `CONCURRENCY_CONFLICT` and the current row, so the client can show "This brew was changed elsewhere" and reload. Creates and pure re-ordering calls do not need a version.

The version is in the body, not an `If-Match` header, because it is easier to carry through the generated client and to log.

### 2.4 Commands, ids and idempotency

- The client may send `X-Command-Id: <uuid>` on any write. If omitted, the server generates one. Either way it is returned in the envelope.
- All `audit_log` rows written by one request share that `command_id`.
- Sending the same `X-Command-Id` twice returns `409` with code `COMMAND_ALREADY_APPLIED`, so a retry after a dropped connection cannot apply an edit twice.

### 2.5 Undo and redo (decision A2)

There is **one** endpoint, `POST /api/commands/{commandId}/undo`. It applies the inverse of a command, built from the `before` and `after` snapshots in `audit_log`, as a **new command** with `undo_of` set. The response is a normal envelope with its own `commandId`.

**Redo is an undo of the undo:** the client calls the same endpoint with the `commandId` that the undo returned. The client keeps both stacks in memory for the session (V13), the server keeps no session state.

If a row touched by the command has changed since, the endpoint returns `409` with code `UNDO_CONFLICT` and lists the rows, and nothing is changed.

### 2.6 Errors

Errors use RFC 9457 `application/problem+json` with a stable `code`:

```json
{
  "type": "urn:brewtrack:problem:TAP_ALREADY_HAS_KEG",
  "title": "Tap already has a keg",
  "status": 409,
  "code": "TAP_ALREADY_HAS_KEG",
  "detail": "Tap 1 is serving Winter Stout. Clear the tap or replace the keg.",
  "errors": { "kegFillId": ["Keg fill is already on another tap."] },
  "current": null
}
```

| Status | Used for |
|--------|----------|
| `400` | Malformed or invalid input. `errors` maps field names to messages. |
| `404` | Unknown id, or a retired or deleted row that cannot be used here. |
| `409` | A rule would be broken: concurrency, duplicate command, unique constraint, or a confirmation is needed. |
| `422` | Not used. Validation is always `400`. |
| `500` | Unexpected. The body carries a correlation id that is also in the logs. |

### 2.7 Retired and deleted rows

List endpoints hide retired fermenters, kegs, taps, locations and types, and soft-deleted brews, unless `includeRetired=true` is passed. By-id reads always work, so history screens can show them.

### 2.8 Ordering

Lists with a user-defined order (fermenters, kegs, locations, types, taps) are returned in `sortOrder`. They are re-ordered with a `PUT …/order` call that sends the **complete ordered list of ids**, in one command.

---

## 3. Resource Overview

```mermaid
flowchart LR
    subgraph Platform
        P1["/health, /api/status"]
        P2["/api/settings"]
        P3["/api/history, /api/commands/id/undo"]
        P4["/api/export, /api/import"]
    end
    subgraph Brews
        B1["/api/calendar"]
        B2["/api/fermenters"]
        B3["/api/brews"]
    end
    subgraph Kegs
        K1["/api/keg-grid"]
        K2["/api/kegs"]
        K3["/api/keg-fills"]
        K4["/api/keg-loans"]
    end
    subgraph Taps
        T1["/api/tap-board"]
        T2["/api/tap-locations, /api/tap-types"]
        T3["/api/taps"]
        T4["/api/tap-queue-items"]
    end
```

Read models (`/api/calendar`, `/api/keg-grid`, `/api/tap-board`) exist for the three main screens. They return everything a screen needs in one request.

---

## 4. Platform (step 0)

| Method | Path | Purpose | Notes |
|--------|------|---------|-------|
| `GET` | `/health` | Liveness for Docker | Returns `200` when the process and database respond. No auth, not under `/api`. |
| `GET` | `/api/status` | App version, server time, provider list | Lists each provider with its health and whether it is syncing (section 11a). Drives the status banner (G2). |
| `GET` | `/api/settings` | All settings as `{ "key": value }` | Keys listed in the Data Model, section 3.1. |
| `PATCH` | `/api/settings` | Change one or more settings | Body is a partial `{ "key": value }` map. Unknown keys and wrong value types return `400`. One command. |
| `GET` | `/api/history` | Audit log, newest first | Filters: `entityType`, `entityId`, `commandId`. Cursor paging: `before` (audit id) and `limit` (default 50, maximum 200). |
| `GET` | `/api/history/{commandId}` | Every row one command changed | Used by the history drawer detail. |
| `POST` | `/api/commands/{commandId}/undo` | Undo, or redo, one command | See 2.5. |
| `GET` | `/api/export` | Versioned JSON export of all local data | `Content-Disposition: attachment`. See section 9. |
| `POST` | `/api/import/preview` | Validate an export and report what a restore would replace | Body is the export document. Returns a `previewToken`. Writes nothing. |
| `POST` | `/api/import` | Full replace from an export (V19) | Body `{ "previewToken", "confirmReplace": true }`. See section 9. |

`GET /api/history` entries carry a server-built `summary` such as "Moved *Pale Ale* from Bucket A W47 to Conical 2 W48", plus `command`, `at`, `entityType`, `entityId`, `commandId`, `undoOf` and `undone` (true if a later command reversed it). The summary is built from the command name and the before and after snapshots, so the data model gains a `command` column on `audit_log` (decision A8).

---

## 5. Brews Module (step 1)

### 5.1 Calendar read model

`GET /api/calendar?from=2026-10-19&to=2027-01-10&includeRetired=false`

`from` and `to` are Mondays and are inclusive. The span is limited to 110 weeks.

```json
{
  "from": "2026-10-19",
  "to": "2027-01-04",
  "weeks": [
    { "weekStart": "2026-10-19", "isoYear": 2026, "isoWeek": 43, "month": "2026-10", "isCurrent": false },
    { "weekStart": "2026-11-09", "isoYear": 2026, "isoWeek": 46, "month": "2026-11", "isCurrent": true }
  ],
  "fermenters": [
    { "id": "…", "name": "Conical 1", "type": "conical", "capacityL": 60, "pressureCapable": true,
      "tempControlled": true, "sortOrder": 1, "retiredAt": null, "version": "…" }
  ],
  "brews": [
    { "id": "…", "name": "Pale Ale", "style": "Best Bitter", "colour": "#3F6BB5",
      "fermenterId": "…", "startWeek": "2026-11-23", "durationWeeks": 3, "endWeek": "2026-12-14",
      "volumeL": 20, "notes": "Dry hop on day 4.", "source": "planned",
      "bfBatchId": null, "bfRecipeId": null, "isDone": false, "version": "…" }
  ],
  "overlaps": [
    { "fermenterId": "…", "brewIds": ["…", "…"], "fromWeek": "2026-11-23", "toWeek": "2026-11-23" }
  ],
  "unscheduledCount": 2,
  "layers": { "deadlines": [] }
}
```

- `weeks` carries the ISO labels, so the client never calculates ISO weeks.
- `endWeek` is exclusive (the Monday after the last week), and the editor shows "Ends Sun …" from it.
- `fermenters` includes retired ones that have brews in range, or all retired ones with `includeRetired=true`.
- `layers.deadlines` is empty until step 4.
- `unscheduled` lists the brews with no slot (what the tray shows), and `unscheduledCount` is its length. (Added while building step 1, so the tray needs no second request.)
- Numbers in requests must be JSON numbers. `"3"` is refused, so the generated client types say plainly `integer` or `number`.

### 5.2 Fermenters

| Method | Path | Purpose | Request body | Result |
|--------|------|---------|--------------|--------|
| `GET` | `/api/fermenters` | List | query `includeRetired` | array |
| `POST` | `/api/fermenters` | Create | `name`, `type`, `capacityL`, `pressureCapable`, `tempControlled`, `notes?` | `201`, envelope. `sortOrder` goes last. |
| `GET` | `/api/fermenters/{id}` | One | | fermenter |
| `PUT` | `/api/fermenters/{id}` | Edit | the fields above plus `version` | envelope |
| `POST` | `/api/fermenters/{id}/retire` | Retire (UI: Retire) | `version` | envelope. Warns `FERMENTER_HAS_FUTURE_BREWS` with the brew ids (they stay in place). |
| `POST` | `/api/fermenters/{id}/restore` | Restore | `version` | envelope |
| `PUT` | `/api/fermenters/order` | Re-order | `{ "ids": [ … ] }` | envelope with the new order |

Errors: `FERMENTER_NAME_TAKEN` (`409`, name unique among active), `FERMENTER_RETIRED` (`409` on edits that need an active fermenter).

### 5.3 Brews

| Method | Path | Purpose | Request body | Result |
|--------|------|---------|--------------|--------|
| `GET` | `/api/brews` | List | query `from`, `to` (overlapping range), `unscheduled=true`, `q` (name search), `includeDeleted` | array |
| `POST` | `/api/brews` | Create (`CreateBrew`) | `name`, `style?`, `colour?` (assigned from the palette if omitted), `volumeL?`, `notes?`, and optionally the slot: `fermenterId`, `startWeek`, `durationWeeks` | `201`, envelope with `BREW_OVERLAP` warnings |
| `GET` | `/api/brews/{id}` | One | | brew |
| `PUT` | `/api/brews/{id}` | Edit (`UpdateBrew`, editor Done) | all editable fields plus `version`. The slot fields follow the all-or-nothing rule. | envelope |
| `POST` | `/api/brews/{id}/move` | Move (`MoveBrew`: drag body, week and row buttons) | `fermenterId`, `startWeek`, `version` | envelope |
| `POST` | `/api/brews/{id}/resize` | Resize (`ResizeBrew`: drag a handle, shorter or longer) | `startWeek`, `durationWeeks`, `version` | envelope |
| `POST` | `/api/brews/{id}/unschedule` | Clear the slot (`UnscheduleBrew`) | `version` | envelope |
| `POST` | `/api/brews/{id}/duplicate` | Copy into the next free weeks (`DuplicateBrew`) | none | `201`, envelope |
| `DELETE` | `/api/brews/{id}` | Soft delete (`DeleteBrew`) | query `version`, and `force=true` to confirm | envelope. |
| `POST` | `/api/brews/{id}/restore` | Bring a deleted brew back | `version` | envelope. Used mainly by undo, and by "recently deleted" if added later. |

Rules:

- `move`, `resize` and `duplicate` are separate endpoints, rather than one `PUT`, so the audit log and history record what the user actually did.
- `move` to a **retired** fermenter returns `409` `FERMENTER_RETIRED`.
- Every endpoint that sets a slot returns `BREW_OVERLAP` warnings for each overlapping brew (B5). The save always succeeds.
- `DELETE` on a brew that has keg fills returns `409` `BREW_HAS_KEG_FILLS` (with the count) unless `force=true`. With `force`, the brew name is copied into `keg_fill.label` first (Data Model 7.1). Queue items for the brew are removed in the same command.
- `duplicate` finds the first run of free weeks of the same length in the same fermenter, starting after the original ends. If the brew has no slot, the copy has none.
- `bfBatchId` and `bfRecipeId` are accepted from step 3 onwards. Until then a request that sets them returns `400` `NOT_AVAILABLE_YET`.

---

## 6. Kegs Module (step 2)

### 6.1 Keg grid read model

`GET /api/keg-grid?from=2026-11-09&weeks=8&includeRetired=false`

```json
{
  "weeks": [
    { "weekStart": "2026-11-09", "isoYear": 2026, "isoWeek": 46, "isCurrent": true }
  ],
  "rows": [
    {
      "keg": { "id": "…", "name": "Keg 07", "volumeL": 19, "type": "corny ball-lock", "version": "…" },
      "loan": { "id": "…", "borrower": "Sam", "dateOut": "2026-10-30", "expectedReturn": "2026-11-20", "overdue": false },
      "onTap": { "tapId": "…", "tapName": "Tap 2" },
      "current": { "fillId": "…", "beer": "Winter Stout", "colour": "#5B3A2E", "filledWeek": "2026-11-02" },
      "cells": [
        { "weekStart": "2026-11-09", "state": "occupied", "fillId": "…", "beer": "Winter Stout", "colour": "#5B3A2E", "overlap": false },
        { "weekStart": "2026-11-16", "state": "empty", "fillId": null, "beer": null, "colour": null, "overlap": false }
      ]
    }
  ]
}
```

- `state` is `empty`, `occupied` or `newlyFilled`, calculated by the rules in Data Model 5.2. `overlap` marks cells where two fills cover the same keg and week.
- `weeks` defaults to 8 (the K3 view), up to 52 (a year).
- Clicking a cell opens the fill via `fillId`, an empty cell creates a fill pre-filled with the keg and week.

### 6.2 Kegs

| Method | Path | Purpose | Request body |
|--------|------|---------|--------------|
| `GET` | `/api/kegs` | List (query `includeRetired`) | |
| `POST` | `/api/kegs` | Create | `name`, `volumeL`, `type`, `notes?` |
| `GET` | `/api/kegs/{id}` | One, with current fill, open loan and tap | |
| `PUT` | `/api/kegs/{id}` | Edit | fields plus `version` |
| `POST` | `/api/kegs/{id}/retire` | Retire. Warns `KEG_HAS_OPEN_FILL`, `KEG_ON_LOAN`, `KEG_ON_TAP`. | `version` |
| `POST` | `/api/kegs/{id}/restore` | Restore | `version` |
| `PUT` | `/api/kegs/order` | Re-order | `{ "ids": [ … ] }` |
| `GET` | `/api/kegs/{id}/fills` | Fill history, newest first | |

Errors: `KEG_NAME_TAKEN`.

### 6.3 Keg fills

| Method | Path | Purpose | Request body |
|--------|------|---------|--------------|
| `GET` | `/api/keg-fills` | List | query `kegId`, `brewId`, `status`, `from`, `to` |
| `POST` | `/api/keg-fills` | Create one fill | `kegId`, `brewId?`, `label?` (one of the two), `volumeL`, `filledWeek`, `expectedEmptyWeek?`, `status` (default `planned`), `notes?` |
| `POST` | `/api/brews/{brewId}/keg-fills` | **Split a batch** across kegs in one command (K8) | `{ "fills": [ { "kegId", "volumeL", "filledWeek", … } ] }` |
| `GET` | `/api/keg-fills/{id}` | One | |
| `PUT` | `/api/keg-fills/{id}` | Edit, including `status` in any direction (K4) | fields plus `version` |
| `POST` | `/api/keg-fills/{id}/empty` | Mark emptied (sets `status` and `emptiedWeek`, default this week) | `emptiedWeek?`, `version` |
| `DELETE` | `/api/keg-fills/{id}` | Remove a mistaken fill (decision A5) | query `version` |

Rules:

- `POST` returns warnings `KEG_FILL_OVERLAP` (another fill covers the keg in those weeks), `FILL_EXCEEDS_KEG_VOLUME`, and `KEG_ON_LOAN` (the keg is currently out). None block the save.
- If the brew is given, the brew must exist and not be deleted (`404` otherwise).
- `DELETE` is refused with `409` `FILL_HAS_TAP_HISTORY` when any tap assignment references the fill. Such a fill is marked `emptied` instead.
- `estimatedEmptyAt` is read-only here and is written only by the KegKing adapter in phase 2.
- A fill is `emptied` exactly when it has an `emptiedWeek`. Creating or editing a fill with status `emptied` and no `emptiedWeek` uses the current week (never before the fill week); any other status clears it. Neither `expectedEmptyWeek` nor `emptiedWeek` may be before `filledWeek`.
- `PUT` takes the whole fill, including `kegId` (to move it to another active keg), `brewId`, `label`, `status` and `emptiedWeek`.

### 6.4 Keg loans

| Method | Path | Purpose | Request body |
|--------|------|---------|--------------|
| `GET` | `/api/keg-loans` | List | query `open=true`, `overdue=true`, `kegId` |
| `POST` | `/api/kegs/{id}/loans` | Loan a keg out | `borrower`, `dateOut`, `expectedReturn`, `notes?` |
| `PUT` | `/api/keg-loans/{id}` | Edit | fields plus `version` |
| `POST` | `/api/keg-loans/{id}/return` | Mark returned | `returnedOn?` (default today), `version` |

Errors: `KEG_ALREADY_LOANED` (one open loan per keg), `400` for `expectedReturn` before `dateOut`. Loans are never deleted.

---

## 7. Taps Module (step 2)

### 7.1 Tap board read model

`GET /api/tap-board?includeRetired=false`

```json
{
  "locations": [
    {
      "id": "…", "name": "Kitchen",
      "taps": [
        {
          "tap": { "id": "…", "name": "Tap 1", "typeId": "…", "typeName": "Normal", "version": "…" },
          "current": {
            "assignmentId": "…", "since": "2026-11-02T18:00:00Z",
            "kegFill": { "id": "…", "kegId": "…", "kegName": "Keg 07", "volumeL": 19 },
            "beer": { "brewId": "…", "name": "Winter Stout", "style": "Imperial Stout", "colour": "#5B3A2E" },
            "volumeRemainingL": null
          },
          "queue": [
            { "id": "…", "brewId": "…", "beerName": "West Coast IPA", "colour": "#E9A23B",
              "indicativeDate": "2026-12-10", "kegFillId": null, "sortOrder": 1,
              "brewState": "fermenting" }
          ]
        }
      ]
    }
  ]
}
```

- `volumeRemainingL` is always `null` until the KegKing adapter exists (phase 2).
- `brewState` for a queue item is `planned`, `fermenting`, `ready` (block ended) or `unscheduled`, derived from the brew's slot, so the board can show whether the beer exists yet (V22).
- Taps with no current keg have `current: null`.

### 7.2 Locations and types

`/api/tap-locations` and `/api/tap-types` have the same shape:

| Method | Path | Purpose | Request body |
|--------|------|---------|--------------|
| `GET` | `/api/tap-locations`, `/api/tap-types` | List (query `includeRetired`) | |
| `POST` | same | Create | `name` |
| `PUT` | `…/{id}` | Rename | `name`, `version` |
| `POST` | `…/{id}/retire`, `…/{id}/restore` | Retire or restore | `version` |
| `PUT` | `…/order` | Re-order | `{ "ids": [ … ] }` |

Retiring a location or type that active taps still use returns a `LOCATION_IN_USE` or `TYPE_IN_USE` **warning**. The taps keep it (V10).

### 7.3 Taps

| Method | Path | Purpose | Request body |
|--------|------|---------|--------------|
| `GET` | `/api/taps` | List (query `includeRetired`, `locationId`) | |
| `POST` | `/api/taps` | Add a tap | `name`, `locationId`, `typeId`, `notes?` |
| `PUT` | `/api/taps/{id}` | Edit | fields plus `version` |
| `POST` | `/api/taps/{id}/retire` | Retire. Ends the current assignment and removes queue items in the same command. | `version` |
| `POST` | `/api/taps/{id}/restore` | Restore | `version` |
| `PUT` | `/api/taps/order` | Re-order, and move between locations | `{ "items": [ { "id", "locationId" } ] }` |
| `POST` | `/api/taps/{id}/assign` | Put a keg on the tap (`AssignKegToTap`, drag and drop) | `kegFillId`, `at?` (default now) |
| `POST` | `/api/taps/{id}/clear` | Take the keg off, leave the tap empty | `at?` |
| `GET` | `/api/taps/{id}/history` | Past assignments, newest first | |

`assign` is one command (Data Model section 10): it ends the tap's current assignment, inserts the new one, and removes the first queue item if it matches the fill's brew. The envelope's `data` lists `endedAssignment`, `newAssignment` and `consumedQueueItemId`.

Errors:

- `FILL_ALREADY_ON_TAP` (`409`): the fill is on another tap. The body names that tap, and `current` holds `tapId`, `tapName` and `fillId`. The client may retry with `moveFromTap=true`, which clears the other tap in the same command (dragging a keg from tap to tap).
- `TAP_RETIRED` (`409`).
- `TAP_ALREADY_HAS_KEG` is **not** an error for `assign`, because replacing is the normal case. It appears only if `replace=false` is sent, for a UI that wants to ask first.

### 7.4 Queue

| Method | Path | Purpose | Request body |
|--------|------|---------|--------------|
| `GET` | `/api/taps/{id}/queue` | The tap's queue in order | |
| `POST` | `/api/taps/{id}/queue` | Add a planned beer | `brewId`, `kegFillId?`, `indicativeDate?`, `notes?`. Added at the end, or at `position`. |
| `PUT` | `/api/tap-queue-items/{id}` | Edit | `kegFillId?`, `indicativeDate?`, `notes?`, `version` |
| `PUT` | `/api/taps/{id}/queue/order` | Re-order | `{ "itemIds": [ … ] }`, must be the complete current set |
| `DELETE` | `/api/tap-queue-items/{id}` | Remove an item | query `version` |

`brewId` may be a brew that is not kegged yet (V22). `kegFillId`, if given, must belong to the same brew. Moving an item to another tap is a `DELETE` plus `POST` in the UI, or the same call can carry `tapId` on `PUT` (decision A9).

---

## 8. Warning and Error Catalogue

### 8.1 Warnings (the request succeeded)

| Code | Raised by | Meaning |
|------|-----------|---------|
| `BREW_OVERLAP` | create, update, move, resize, duplicate, restore | The slot overlaps another active brew in the same fermenter. |
| `FERMENTER_HAS_FUTURE_BREWS` | retire fermenter | Brews still planned after today stay in place. |
| `FILL_EXCEEDS_KEG_VOLUME` | create or edit fill | Fill volume is above the keg volume. |
| `KEG_FILL_OVERLAP` | create or edit fill | Two fills cover the same keg and week. |
| `KEG_ON_LOAN` | create fill, retire keg | The keg is currently loaned out. |
| `KEG_HAS_OPEN_FILL`, `KEG_ON_TAP` | retire keg | The keg still has a live fill or is on a tap. |
| `LOCATION_IN_USE`, `TYPE_IN_USE` | retire | Active taps still use it. |
| `QUEUE_BREW_DELETED` | queue read | The queued brew was deleted (removed in the same command, so normally unseen). |

### 8.2 Errors

| Code | Status | Meaning |
|------|--------|---------|
| `VALIDATION_FAILED` | `400` | Field errors in `errors`. |
| `NOT_A_MONDAY` | `400` | A week value is not a Monday. |
| `SLOT_INCOMPLETE` | `400` | Only some of fermenter, start week and duration were given. |
| `NOT_AVAILABLE_YET` | `400` | A field belongs to a later step (for example Brewfather tags). |
| `NOT_FOUND` | `404` | Unknown id, or an unusable retired or deleted row. |
| `CONCURRENCY_CONFLICT` | `409` | The `version` is stale. The body carries the current row. |
| `COMMAND_ALREADY_APPLIED` | `409` | Repeated `X-Command-Id`. |
| `UNDO_CONFLICT` | `409` | A row changed since the command being undone. |
| `FERMENTER_NAME_TAKEN`, `KEG_NAME_TAKEN`, `TAP_NAME_TAKEN`, `LOCATION_NAME_TAKEN`, `TYPE_NAME_TAKEN` | `409` | Name already used by an active row. |
| `FERMENTER_RETIRED`, `TAP_RETIRED` | `409` | The target is retired. |
| `BREW_HAS_KEG_FILLS` | `409` | Deleting needs `force=true`. |
| `FILL_HAS_TAP_HISTORY` | `409` | The fill cannot be deleted. |
| `FILL_ALREADY_ON_TAP` | `409` | The fill is on another tap. |
| `KEG_ALREADY_LOANED` | `409` | The keg already has an open loan. |
| `LOAN_ALREADY_RETURNED` | `409` | The loan is already marked returned. |
| `KEG_RETIRED` | `409` | The keg is retired, so it cannot take a fill or a loan. Restore it first. |
| `LOCATION_RETIRED`, `TYPE_RETIRED` | `409` | A tap cannot be put in, or given, a retired location or type. |
| `TAP_ALREADY_HAS_KEG` | `409` | `assign` with `replace=false` on a tap that has a keg. |
| `BATCH_ALREADY_LINKED` | `409` | A batch can belong to one live brew only. |
| `NO_DRIFT` | `409` | `keep` on an override that Brewfather has not changed. |
| `IMPORT_*` | `400` or `409` | See section 9. |

---

## 9. Export and Import

### 9.1 Export

`GET /api/export` streams the document described in Data Model section 9, with `Content-Disposition: attachment; filename="brewtrack-2026-11-12.json"`. It reads from a single transaction snapshot, so it is consistent while edits continue.

### 9.2 Import (full replace, V19)

Two calls, so the server, not only the UI, enforces the confirmation:

1. `POST /api/import/preview` with the export document. The server validates `format_version`, schema and references, and returns:

   ```json
   {
     "previewToken": "…",
     "formatVersion": 1,
     "upgradedFrom": null,
     "willReplace": { "fermenters": 4, "brews": 38, "kegs": 12, "keg_fills": 61, "taps": 6 },
     "current": { "fermenters": 3, "brews": 20, "kegs": 12, "keg_fills": 40, "taps": 6 },
     "expiresAt": "2026-11-12T09:45:00Z"
   }
   ```

   The token is valid for 15 minutes and is tied to that exact document, which the server holds temporarily.
2. `POST /api/import` with `{ "previewToken": "…", "confirmReplace": true }`. The server first writes an automatic export to the backup volume, then replaces everything in one transaction. The response names the backup file.

Errors: `IMPORT_FORMAT_UNSUPPORTED` (newer than this app), `IMPORT_INVALID` (with `errors` listing the problems), `IMPORT_TOKEN_EXPIRED`, `IMPORT_NOT_CONFIRMED`. The import is **not** a command and cannot be undone through the history. The automatic backup is the way back.

---

## 10. Implementation Notes (ASP.NET Core)

| Topic | Approach |
|-------|----------|
| Style | Minimal APIs, one endpoint group per module (`/api/brews`, …). Handlers are thin and call a command handler. |
| Command pipeline | One transaction per request: validate → load rows (checking `version`) → apply the change → compute warnings → write `audit_log` → commit. The envelope is built from the result. |
| Handlers | One class per command (`MoveBrewHandler`, `AssignKegToTapHandler`, …), unit-testable without HTTP. Handlers return a result carrying the changed rows and warnings. |
| Validation | A validator per request type (FluentValidation or an equivalent). Failures become `VALIDATION_FAILED` problem details. |
| Read models | Calendar, keg grid and tap board are SQL or EF queries that shape the response directly. They do not load full entities. |
| Time | An `IClock` abstraction, so "current week", `isCurrent` and `overdue` are testable. |
| OpenAPI | Generated from the endpoints. Each operation has a stable `operationId` (`brews_move`) and a tag per module. The document is published at `/api/openapi.json` and checked into the repo, so contract changes show up in review. |
| TypeScript client | Types generated with `openapi-typescript` and called through `openapi-fetch`. A CI step regenerates the client and fails if it differs from the committed one. |
| Live updates | None in v1. The client refetches the read model after each command and when the window regains focus, which covers two devices at once for a single user. Server-sent events can be added later without changing the endpoints. |
| Logging | Each request logs method, path, `commandId`, status and duration. Request bodies are not logged. |

---

## 11. Later Steps (indicative)

| Step | Endpoints that will be added |
|------|------------------------------|
| 3 Brewfather | `GET /api/status` gains providers, `POST /api/integrations/brewfather/refresh`, `GET /api/brewfather/batches` and `/recipes` (from the cache), brew tagging through `PUT /api/brews/{id}`, overrides under `/api/overrides`. |
| 4 Competitions | `/api/competitions`, `/api/competition-entries`, `/api/scoresheet-links`, `/api/boty?year=`, `/api/medals`, `/api/notifications` (list, mark shown). The calendar's `layers.deadlines` is filled. |
| 5 Ingredients | `/api/ingredients/usage?year=`, `/api/ingredient-groups`, `/api/ingredient-aliases`, chart data endpoints. |
| 6 Dashboard | `/api/dashboard`, composed from the other read models. |
| 7 Phase 2 | KegKing and Docmost adapters feed existing fields (`estimatedEmptyAt`, `volumeRemainingL`). |

---

## 11a. Brewfather (step 3, as built)

| Method | Path | Purpose | Notes |
|--------|------|---------|-------|
| `POST` | `/api/integrations/{provider}/refresh` | Start a sync now | Answers at once with `{ started, alreadyRunning, provider }`. `?wait=true` waits for the sync to finish. One sync runs at a time. `404` for an unknown provider. An unconfigured provider answers `started: false`. |
| `GET` | `/api/brewfather/batches` | The cached batches, newest first | Query `status`, `q` (name, style or `#number`), `linked`, `includeHidden`. Each carries the effective values, `upstream` (what Brewfather says for the overridable fields), its `overrides`, `hasDrift`, and `brewId` of the brew it is linked to. |
| `GET` | `/api/brewfather/batches/{id}` | One batch | Adds the merged ingredient lines and the readings (oldest first, with when they were fetched). |
| `POST` | `/api/brewfather/batches/{id}/brew` | A brew from the batch | Returns the brew already linked to it if there is one (no change, no audit row). Otherwise creates one with source `from_batch`. |
| `GET` | `/api/brewfather/recipes`, `/recipes/{id}` | The cached recipes | Query `q`. |
| `GET` | `/api/brewfather/inventory` | The cached inventory | Query `type` (`fermentables`, `hops`, `miscs`, `yeasts`). Units are explicit. |
| `GET` | `/api/overrides` | Overrides | Query `entityType`, `entityId`, `drifted`. |
| `PUT` | `/api/overrides` | Set or change an override | `{ entityType, entityId, field, value }`. Overridable: batch `name`, `brewDate`, `styleName`; recipe `name`, `styleName`. |
| `POST` | `/api/overrides/{id}/keep` | Keep my value after Brewfather changed it | `version`. `409` `NO_DRIFT` when there is nothing to resolve. |
| `DELETE` | `/api/overrides/{id}` | Clear an override (or accept Brewfather's new value) | query `version`. |

`GET /api/status` lists each provider with `state` (`unknown`, `healthy`, `degraded`, `down`, `unconfigured`), `lastSuccessAt`, `lastAttemptAt`, `lastError` and `syncing`. `PUT` and `POST /api/brews` take `bfBatchId` and `bfRecipeId` (blank clears the link). A tag must be in the cache (`400` otherwise, with a message to refresh), and a batch belongs to one live brew (`409` `BATCH_ALREADY_LINKED`).

---

## 11b. Competitions (step 4, as built)

| Method | Path | Purpose | Notes |
|--------|------|---------|-------|
| `GET` | `/api/competitions` | The competitions, newest season first | Query `includeRetired`, `year`. Each carries the dates that apply, the proposed ones, whether each derived date is manual, and `entryCount`. |
| `POST` | `/api/competitions` | Add one | `conditionBy` and `brewBy` are only dates the user typed. Null means use the proposed date. |
| `GET`, `PUT` | `/api/competitions/{id}` | Read, edit | `PUT` needs the `version`. A date sent is manual, and a date left null follows the shipping deadline. |
| `POST` | `/api/competitions/{id}/retire`, `/restore` | Archive, bring back | |
| `POST` | `/api/competitions/{id}/reset-deadlines` | Hand dates back to the calculation | Body `fields`: `conditionBy`, `brewBy`. |
| `GET`, `POST` | `/api/competition-entries` | List, enter a beer | Query `competitionId`, `brewId`, `includeRetired`. `POST` takes a `brewId` or a `bfBatchId` (a brew is made from the batch if there is none). Warns `COMPETITION_ENTRY_LIMIT`, `ENTRY_DUPLICATE` and `ENTRY_DEADLINE_PASSED`, never blocks. |
| `GET`, `PUT` | `/api/competition-entries/{id}` | Read, edit | A judged entry stays judged. |
| `PUT` | `/api/competition-entries/{id}/result` | Record or clear a result | Medal, placing, score, notes. With nothing in it the result is cleared and the entry goes back to `entered`. |
| `POST` | `/api/competition-entries/{id}/retire`, `/restore` | Withdraw, bring back | |
| `POST`, `DELETE` | `/api/scoresheet-links`, `/{id}` | Add or remove a link | http or https only. A repeated link is `SCORESHEET_EXISTS`. |
| `GET` | `/api/medals` | The medal tally | Query `year`, `competitionId`. No filter is all time. Lists the seasons that have a competition. |
| `GET` | `/api/boty` | Brewer of the Year | Query `year` (default the current year). Only competitions that count. |
| `GET` | `/api/notifications` | The reminders | Query `popups=true` for those still due a pop-up. Evaluates the deadlines first. |
| `POST` | `/api/notifications/shown` | Mark pop-ups shown | Body `ids`. |

The calendar's `layers.deadlines` now lists a marker per brew-by, condition-by, shipping and entry date of each active competition in view, each with its `weekStart`.

---

## 11c. Ingredients (step 5, as built)

| Method | Path | Purpose | Notes |
|--------|------|---------|-------|
| `GET` | `/api/ingredients/report` | The report for a year, or every year | Query `year`. Returns `years` (those with a counted batch, newest first), `batches` (how many count) and `categories`: for each of `malt`, `hop`, `yeast`, `adjunct`, `style` a list of rows `{ ref, name, assigned, batches, totals[{unit, amount}], variants[] }`. `ref` is `g:<group id>` or `k:<normalised name>`. Amounts are grams and millilitres. |
| `GET` | `/api/ingredients/lines` | The batch lines behind one row | Query `category`, `ref`, `year`. Each line has the batch, its date, the name as written, the amount (canonical and as Brewfather has it) and the inventory id. For styles the lines are the batches. |
| `GET` | `/api/ingredients/needs-grouping` | Names with no group yet, across every counted batch | Shrinks as names are assigned. |
| `GET` | `/api/ingredients/charts` | Pie chart data | Query `year`. `styles` by batches and `hops` by grams, largest first. The screen gathers small slices under Other. |
| `POST` | `/api/ingredients/rederive` | Rebuild the usage from the stored snapshots | For after a rule change. Not an undoable change. The first report after an upgrade does this by itself. |
| `GET`, `POST` | `/api/ingredients/groups` | List (query `category`), create | `POST` takes `category` and `name`. A repeated name is `GROUP_EXISTS`. |
| `PUT`, `DELETE` | `/api/ingredients/groups/{id}` | Rename, delete | Both need the `version`. A group with names is `GROUP_HAS_NAMES`. |
| `POST` | `/api/ingredients/groups/{id}/merge` | Merge into another group | Body `targetId`. Same category only. Moves every name, removes the source, and undoes as one command. |
| `POST` | `/api/ingredients/aliases` | Assign a name to a group | Body `category`, `name`, `groupId`. With no group the name gets a group of its own (or the existing group of that name). Moves the name if it was in another group. |
| `DELETE` | `/api/ingredients/aliases/{id}` | Take a name out of its group | The group stays. |

The sync now fills `ingredient_usage` as it fills the cache. Every group and name change is a command with an audit row and an undo.

---

## 11d. Dashboard (step 6, as built)

| Method | Path | Purpose | Notes |
|--------|------|---------|-------|
| `GET` | `/api/dashboard` | Everything the home screen shows, in one read | Read-only. Returns `generatedAt`, `today` and `currentMonday` (in the display time zone) and six sections: `providers`, `calendar`, `taps`, `kegs`, `competitions`, `batches`. |

**Sections.** Each section is `{ state, data, error }`. `state` is `ok` or `unavailable`. When a section cannot be built, `data` is null and `error` says so in plain words; the details go to the log and never to the client. The other sections still return, so one failure never blanks the page. Cancellation is not a failure.

| Section | Data | Window and rules |
|---------|------|------------------|
| `providers` | The same list as `/api/status` | |
| `calendar` | The calendar read model (`/api/calendar`), unchanged | This week and the next four (five Mondays), retired fermenters only while they have a brew in view. Includes the deadline flags. |
| `taps` | The tap board (`/api/tap-board`), unchanged | Active locations and taps. |
| `kegs` | `emptySoon` and `loans`, with `emptySoonWeeks` | Empty soon: filled (not planned, not emptied) fills whose last week is this week or within the next two. A fill whose expected week has passed but is not marked emptied is still listed, with `late: true`. Open-ended fills are left out. `loans` are the open loans (`/api/keg-loans?open=true`), each with its overdue flag. |
| `competitions` | `deadlines` and `boty` | Deadlines from today for 60 days (brew by, condition by, ship by, entries close, for active competitions). `boty` is `/api/boty` for the current season. |
| `batches` | `batches`: each `{ batch, latest, readingCount, readingsFetchedAt }` | Batches that are Brewing, Fermenting or Conditioning, not hidden or archived, newest first. `batch` is the same as the Brewfather batch list, so overrides apply. `latest` is the newest reading, or null. Read from the saved copy, so it works when Brewfather is down. |

The dashboard stores nothing and writes no audit rows. Each section is built from the owning module's own reader, so the numbers cannot drift from the module pages; the integration tests compare them.

---

## 11e. Order planner (as built)

Reads only: nothing is written, audited or undoable. Names are matched through the ingredient groups (section 11c).

| Endpoint | Returns |
|----------|---------|
| `GET /api/planning/brews` | The calendar brews still to be brewed, where each one's ingredients come from (`batch`, `recipe` or none, with the reason), the current week and the lead time |
| `GET /api/planning/requirements?brewId=…` | For the chosen brews (200 at most): one row per ingredient and unit with required, held, difference, status (`ok`, `short`, `unmatched`, `units_differ`), the week it runs short, the order-by date and the brews behind it, plus the stock item names |

## 12. Step Mapping

| Step | Endpoints delivered |
|------|---------------------|
| 0 Foundation | Section 4 in full, including export and import for the (empty) set of tables, undo, history, settings, health and status. |
| 1 Brews | Section 5, and the brew and fermenter tables join the export. |
| 2 Kegs and taps | Sections 6 and 7, and their tables join the export. |

---

## 13. Decisions Made Here That Are Worth a Look

I chose these without a direct answer from you. Reply only if you disagree.

| Ref | Choice | Why |
|-----|--------|-----|
| A1 | The row `version` goes in the request body, and a mismatch returns `409`, not `412`. | Simpler for the generated client, and a stale edit is a conflict you resolve in the UI. |
| A2 | Undo and redo share one endpoint. Redo is an undo of the undo. | No second mechanism, and the audit log stays a complete, linear record. |
| A3 | Semantic actions (`move`, `resize`, `assign`, `retire`) are separate `POST` endpoints, not just `PUT`. | History reads naturally ("Moved Pale Ale…"), and each action has its own rules and warnings. |
| A4 | The server computes ISO week labels, overlaps, keg grid cells and queue `brewState`. | One copy of the rules, covered by server tests, with no drift between screens. |
| A5 | A keg fill can be **hard-deleted** when no tap assignment references it. | A mistaken or abandoned plan should be removable. The audit log keeps the record. This relaxes the data model's "no hard deletes" rule for fills only. |
| A6 | Brew `DELETE` of a brew with keg fills needs `force=true`. | Matches the UI design's one confirmation exception (U3). |
| A7 | Import takes two calls (preview, then confirm), and an automatic backup is written first. | The server enforces V19 itself, not just the UI. |
| A8 | `audit_log` gains a `command` text column (for example `MoveBrew`). | Lets the history drawer print readable summaries. |
| A9 | A queue item can move to another tap by sending `tapId` on `PUT`. | Matches drag between tap queues without a delete and recreate. |
| A10 | `assign` replaces the current keg by default, and can move a fill from another tap with `moveFromTap=true`. | Replacing a keg is the everyday case, and a keg physically moves between taps. |
| A11 | Calendar spans are capped at 110 weeks, keg grid at 26. | Keeps responses small. The largest UI range is one year. |
| A12 | No live push in v1. The client refetches after each command and on window focus. | Single user, so conflicts are rare and the optimistic `version` check covers them. |
