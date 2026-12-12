# BrewTrack - Release Notes

## Smaller tap boxes on home

- Each tap box on the home screen is now about half the height, so two full rows show before the card needs to scroll. The beer style is in the tooltip.
- "Needs attention" is shorter and "Competitions" is taller: on a wide screen the cards now line up in two rows, with the fermenters beside "Needs attention" and the taps beside "Competitions".

## Home screen fits the window

- The home screen no longer scrolls as a whole. Each card keeps its title and scrolls on its own, with a shadow showing there is more.
- On a phone, tabs show one card at a time under the four numbers.
- A very short window, such as a phone on its side, still scrolls the page.
- The Brewer of the Year points now have their own number at the top, in place of "Kegs loaned out". Overdue loans still show under "Needs attention".

## New look

**What has changed**

- **Navigation.** A sidebar on wide screens, a rail of icons on a tablet, and a bar along the bottom of a phone with the rest under "More". It shows when Brewfather last synced.
- **Home screen.** Four headline numbers, a five week fermenter timeline, what is on tap, a "Needs attention" list and competitions. "Plan a brew" and "Fill a keg" open the right screen with the form ready.
- **Brew calendar.** Taller rows. On very wide screens the unscheduled brews sit beside the grid.
- **Kegs.** Tiles for on tap, full, empty and loaned out, a filter by state, and a "Fill a keg" button.
- **Taps.** "Take off" and "History" are now under "⋯" on each tap.
- **Competitions.** Each competition's dates run as a strip, showing what has passed and what is next.
- **Order planner.** Counts of what is short, what needs checking and what you have enough of.
- **Brewfather.** Filter buttons instead of dropdowns, and on wide screens a batch opens beside the list.
- **Ingredient usage, reminders and settings.** The same layout as the other screens. Settings are grouped.

**Worth knowing**

- The home screen lists a loaned keg only once it is overdue. The tile counts all loans, and the keg grid lists them.
- The labels round the pie charts have gone. The list under each chart gives the same names, amounts and shares.
- Reminder pop-ups now appear at the bottom right.
- A tap shows a keg glass only once the amount left is known, which needs the KegKing scales (a later phase). Until then it shows the beer's colour.

**For developers**

- No API or database changes.
- A phone-size Playwright project. 779 web unit tests and 66 end to end tests.

## Order planner

**What you can do now**

- **Order Planner page.** Tick brews from the calendar (or pick the next 4, 8 or 12 weeks) and see what they need, what Brewfather's inventory holds, and the difference, for malts, hops, yeast, and adjuncts and salts.
- **Order by.** Where stock runs short, the date to order by: a lead time (2 weeks unless you change it in Settings) before the first brew week that cannot be covered.
- **Which ingredients count.** A brew linked to a Planning batch uses the batch's ingredients, less anything Brewfather has already taken from stock. Otherwise it uses the linked recipe. Brews with neither cannot be ticked, and batches already being brewed are left out.
- **Matching names.** An ingredient that no stock item goes by says "not matched to stock". Open it and pick the stock item it is: the two names join a group, which the ingredient dashboard shares, and the change can be undone.

**Limits**

- Quantities are not scaled when a brew's volume differs from its recipe's. The brew is flagged instead.
- Stock on order but not yet received is not tracked.

**Also changed**

- Brewfather inventory is now fetched with full details, so units come through, and a default recipe quantity is no longer read as stock. Press Refresh once after upgrading.
- The menu bar is more compact, and collapses to a menu button on screens narrower than about 1120 pixels.

**For developers**

- New endpoints `GET /api/planning/brews` and `GET /api/planning/requirements`. No new tables. New setting `planning.order_lead_weeks`.

## Stage 6: Home dashboard

**What you can do now**

- **Home screen.** The state of the brewery on one page, with no need to open another one. Everything on it is read-only, and each widget has a link to the page that owns the data.
- **Providers.** How fresh the Brewfather copy is, with the Refresh button. The home screen reloads when a refresh finishes.
- **Brew calendar.** This week and the next four: which brews are in which fermenter, which start that week, and any competition deadlines that fall in it.
- **Taps.** What is on each tap, how much is left when a scale reading is known, and what is next in the queue.
- **Kegs.** Kegs that should run out this week or in the next two (one that should have run out already stays on the list and says so), and kegs out on loan, overdue ones first.
- **Competitions.** Deadlines in the next 60 days, with how far away each is, and your Brewer of the Year points for the season.
- **Brewfather batches.** Batches being brewed, fermented or conditioned, each with the latest reading and how long ago it was taken ("SG 1.012, 18.5 C, 3 days ago"). Readings are typed in by hand, so this is a line of words, not a chart, and a reading a week old or more is shown as a warning.
- **When Brewfather is down.** A banner says so, and the batches shown are the last saved copy. Everything else is still up to date.
- **When one part fails.** That widget says it could not be read and the others carry on. If the whole page fails to load, it says so and offers Try again, keeping what was on screen.

**For developers**

- New endpoint `GET /api/dashboard` (API Outline section 11d). Six sections, each `{ state, data, error }`, built one after another from the module readers. No new tables, and nothing is written.
- Small additions to the readers it uses: `KegReader.EmptySoonAsync`, `IntegrationReader.ListCurrentAsync` (batches in progress with the latest reading) and `CompetitionReader.MarkersAsync` (typed deadlines). `docs/openapi.json` and the TypeScript client are updated.
- Tests: 477 backend unit (was 467), 370 integration (was 360), 715 frontend (was 687), 57 end to end (was 54). The integration tests check the dashboard against the module endpoints for the same data, in healthy and Brewfather-down states.

## Stage 5: Ingredient dashboard

**What you can do now**

- **Ingredients page.** What you brewed with, for any year or all years together: malts, hops, yeast, adjuncts and salts (water salts included), and styles. Each row shows how many batches used it and the total, and you can sort by name, batches or amount. Batches count from the moment they reach Brewing in Brewfather; a Planning batch does not. The numbers are what each batch used, not what the recipe asked for.
- **Weights in your units.** Kilograms and grams, or pounds and ounces, following the setting. Things that are not a weight (packs of yeast, items) are shown in their own unit.
- **Trace every number.** **Batches** on any row opens the batch lines behind it: which batch, its brew date, what Brewfather calls the ingredient there, and how much that batch used. Open the batch itself to correct its brew date or style. A batch whose date or style you changed is marked, and so is one that Brewfather has since changed.
- **Pie charts.** Styles (by number of batches) and hops (by weight), for the year you pick or overall. Small slices are gathered under Other. Each chart has a list beside it saying the same in words.
- **Group names.** Names that match once case, punctuation and notes like "(aged)" or "(US)" are ignored are counted together already. For the rest (Fuggle and Fuggles, or two names for one malt), open **Group names**: put a name in a group or give it a group of its own, rename a group, take a name out, or merge two groups. The button shows how many names are still waiting. Nothing is merged for you, because different malts can share a base name. A set of hop spellings from the Brewfather spike is grouped to start with. Every change can be undone.
- Groups and the names in them are in the JSON export. A file exported before this stage still imports.

**For developers**

- New tables (migration `Ingredients`): `ingredient_usage` (derived from `bf_raw_snapshot`, not exported), `ingredient_group` and `ingredient_alias` (exported). Export format version is now 3, with an upgrader from version 2 that adds the two group tables empty.
- New endpoints: `/api/ingredients/report`, `lines`, `needs-grouping`, `charts`, `rederive`, `groups` (with `merge`) and `aliases`. `docs/openapi.json` and the TypeScript client are updated.
- A sync replaces the usage rows of each batch it changed, in the same transaction. Overrides, groups and names are applied when the report is read, so changing them needs no sync. `POST /api/ingredients/rederive` rebuilds from the stored snapshots after a rule change, and the first report after an upgrade does it by itself.
- ECharts is a new dependency, loaded on first use as separate files (about 1 MB in all). Only the pie chart, tooltip and canvas renderer are included.
- Tests: 467 backend unit (was 412), 360 integration (was 335), 687 frontend (was 650), 54 end to end (was 51). The integration tests check the report against a second, independent calculation over the same fixtures.

## Stage 4: Competitions, Brewer of the Year and reminders

**What you can do now**

- **Competitions.** Add a competition with its dates, fee, entry limit, eligible styles and shipping details. **Brew by** and **Condition by** are proposed from the shipping (drop-off) deadline, three weeks back each (the lead weeks are in Settings). Type a date to change it: it is marked **Edited** and is never recalculated, even if the shipping date moves. **Reset to proposed** hands it back. Archive a competition when it is over; its medals still count.
- **Entries and results.** Enter a beer from your brews, or from a Brewfather batch you never planned in the app (a brew is made from it). A beer can be in several competitions and a competition can take several entries. Record a medal, a placing, a score and the judges' notes, and link any number of scoresheets (the PDFs stay in Google Drive). Withdraw an entry and it stops counting. You are warned, not stopped, when you go over the entry limit, enter the same beer twice or enter after the deadline.
- **Medal tally.** Gold, silver and bronze, filtered by year, by competition or all time. A placing counts the same as a medal.
- **Brewer of the Year.** Points per medal (3, 2, 1 by default, changeable in Settings) for the season you pick (a season is a calendar year). A competition marked as not counting (for example AABC) still shows its medals in the tally but earns no points.
- **Deadlines on the brew calendar.** A **Deadlines** row above the fermenters flags each brew-by, condition-by, shipping and entry date in its week. Hide it with the **Deadlines** checkbox (remembered in this browser). The Competitions page is the separate view.
- **Reminders.** When a deadline is within a week (Settings), a pop-up appears once. It also covers the end of each brew's fermenter block (package by) and keg loans that are due back. The **Reminders** page lists them all, and a deadline that has passed stays there without popping up again.
- Competitions, entries, scoresheet links and reminders are in the JSON export. A file exported before this stage still imports.

**For developers**

- New tables (migration `Competitions`): `competition`, `competition_entry`, `scoresheet_link`, `notification`, all exported. Export format version is now 2, with an upgrader from version 1 that adds the four tables empty.
- New endpoints: `/api/competitions` (with `reset-deadlines`, `retire`, `restore`), `/api/competition-entries` (with `result`, `retire`, `restore`), `/api/scoresheet-links`, `/api/medals`, `/api/boty`, `/api/notifications` and `/api/notifications/shown`. The calendar's `layers.deadlines` is filled. `docs/openapi.json` and the TypeScript client are updated.
- Dates that are not typed are recalculated on every read from the current shipping date and settings, so a changed lead setting never leaves a stale date. Notifications are evaluated every 15 minutes and whenever they are read; a deadline that has passed never gets a new one.
- "Create a brew from a batch" is now a shared `BrewFromBatch` service that entries use too.
- Tests: 412 backend unit (was 393), 335 integration (was 305), 650 frontend (was 631 after the calendar fixes), 51 end to end (was 46).

## Stage 3: Brewfather integration

**What you can do now**

- **A read-only copy of Brewfather.** BrewTrack reads your batches, recipes and inventory (never writes), keeps a cached copy, and refreshes it every 3 hours (the `sync.interval_minutes` setting) or when you press **Refresh**. Only one sync runs at a time, and a refresh while one is running just waits for it.
- **The Brewfather page** lists the cached batches, newest first, with status, brew date, style and which of your brews each is linked to. Search by name, style or `#number`, filter by status or by whether it is on your brew list, and show hidden ones if you want them. Click a batch for its details: the numbers, the ingredient lines (what the batch used, what the recipe asked for, what Brewfather took from inventory) and the readings with their age. It reads the copy, so it is the same while Brewfather is down.
- **An honest status banner.** "Brewfather is unreachable, showing data from 2 hours ago", or "having problems", with the reason and a **Try again** button, and it clears by itself when Brewfather comes back. A sync that was only skipped (it would have gone over the call budget) is not called a failure. If you have not set up a key, nothing is shown as wrong, the Brewfather page says it is not set up, and Refresh is off.
- **Your own values over Brewfather's.** The name, brew date and style of a batch (and the name and style of a recipe) can be edited. The edited value counts everywhere, it is marked "edited", and Brewfather's value is shown beside it. If Brewfather later changes something you edited, it is flagged ("changed in Brewfather") and nothing happens by itself: for each field you choose **Keep mine** or **Use Brewfather's**. A toolbar button lists everything waiting for a decision. Every choice is an undoable change in the history.
- **Link brews to batches and recipes.** The brew editor has a Brewfather box: link a batch and a recipe by searching the copy, change or unlink them. A batch belongs to one brew. **Add to my brews** on a batch makes a brew from it (name, style, volume, marked as from a batch) or finds the one already linked.
- Edited values are in the JSON export and restored by import. The Brewfather copy is not (it re-syncs), and a restore does not need it.

**Setting it up.** In Brewfather, create an API key under Settings with read scopes only (`batches.read`, `recipes.read`, `inventory.read`). Put the user id and key in `.env` as `BREWFATHER_USER_ID` and `BREWFATHER_API_KEY`, and restart the stack. The key stays on the server: it is never sent to the browser, returned by the API or written to a log (a test checks this).

**For developers**

- New tables (migration `Brewfather`): `bf_batch`, `bf_recipe`, `bf_raw_snapshot` (the raw JSON), `bf_inventory_item`, `bf_reading`, `provider_health` and `override`. Only `override` is exported. A brew's `bf_batch_id` already had a partial unique index, so the database refuses two live brews on one batch.
- New endpoints: `POST /api/integrations/{provider}/refresh` (add `?wait=true` to wait for it), `/api/brewfather/batches`, `/recipes`, `/inventory`, `/api/brewfather/batches/{id}/brew`, and `/api/overrides` (`PUT`, `keep`, `DELETE`). `GET /api/status` now lists providers with `syncing` and `lastAttemptAt`. `PUT` and `POST /api/brews` accept `bfBatchId` and `bfRecipeId`. `docs/openapi.json` and the TypeScript client are updated.
- Provider framework: `ISyncProvider`, a one-at-a-time `SyncCoordinator`, a `SyncScheduler` hosted service, pure `HealthRules` and a rolling-hour `RollingHourLimiter`. A future provider (KegKing) adds one class and registers it.
- The Brewfather client reads with `limit` 50 and `start_after`, asks for `complete=true` on batches and recipes, counts its own calls (Brewfather does not say how many are left), refuses a sync that would not fit in the hour, and honours `Retry-After` on a 429. A sync is read in full first and written in one go, so a failure leaves the old copy as it was. A batch whose revision and timestamp are unchanged is not written. Fermenting batches get their readings every sync and Conditioning ones about daily, so a sync is about 8 calls with the fixture data and 16 to 38 with real data.
- The fixtures in `tests/fixtures/brewfather` come from the spike, with the three open choices settled conservatively (see below). A guard test fails if a fixture ever holds a real-looking id, link, email or person. The tests replay them through `BrewfatherStub`, and the browser tests through a small stand-in server (`docker-compose.e2e.yml`), so the real Brewfather is never called.
- Tests: 393 backend unit (was 273), 305 integration (was 255), 618 frontend (was 558), 43 end to end (was 35).

**Choices made about the fixtures** (from Spike Findings, section 2a)

- `_rev` values are replaced by fake ones (`rev-0001`, and so on), distinct and stable, which is all the change-detection tests need.
- The recipe name that might have been a person's is now "Pale Ale - DME supported".
- Dates are kept as they were, because the time-zone tests depend on their real shape.

**Differences from the design documents** (decided while building, worth a look)

| Design | What was built | Why |
|--------|----------------|-----|
| The refresh endpoint reports the sync | It starts a sync and answers at once, unless `wait=true`. The status endpoint says when it has finished | A sync takes seconds to minutes, which is too long to hold a request open. |
| Inventory is cached | It is cached and readable (`/api/brewfather/inventory`), with no screen yet | The screens that use it are the ingredient dashboard in stage 5. |
| Features needing live data are disabled when a provider is down | Only **Refresh** needs Brewfather, and it stays on when Brewfather is down (that is when to retry). Everything else reads the copy | There is nothing else in this stage that calls Brewfather. |
| Auto-create a brew from a batch when a keg fill or an entry needs it | The command exists (`POST /api/brewfather/batches/{id}/brew`) and the page uses it. Keg fills and competition entries will call it when they take a batch | A keg fill takes a brew or a label today, and entries arrive in stage 4. |
| Overrides can be set on any field | Name, brew date and style of a batch, name and style of a recipe | These are the fields the other screens read. More can be added to one list. |
| Call counter survives a restart | It restarts at zero | The ceiling (300 an hour by default, against Brewfather's 500) leaves room for it, and a restart is rare. |
| Calls are spaced out | Calls are counted against the hourly ceiling but not spaced out within it | A 429 is honoured, which is what protects the key. |

## Stage 2: Kegs and taps

**What you can do now**

- **Keg grid.** A row per keg and a column per ISO week, eight weeks at a time (the window starts a week before this one and steps four weeks at a time, W53 then W01 across the new year included). A cell is empty, **newly filled** (the week the beer went in, with the beer's name) or **occupied** (the weeks after), coloured with the beer's colour. This week's column is highlighted. Two fills covering the same keg and week are both kept and the cell gets a warning icon.
- **Record, edit and remove fills.** Click an empty cell to start a fill for that keg and week, or a filled cell to edit it. Pick a brew or type a beer name, set the volume and the weeks (any date snaps to the Monday of its week, and the dialog says which week that is), and choose planned, filled or emptied, which can move in any direction. **Mark empty** is one click, and removing a mistaken fill needs one confirmation with an Undo afterwards. A fill bigger than the keg, or one that overlaps another fill, or one in a keg that is out on loan, is saved with a warning toast and an Undo. Nothing is blocked.
- **Loans.** Loan a keg out (borrower, date out, expected back), edit the loan, and mark it returned. A loan still out after its expected date is shown as **Overdue** on the keg, with the number of days, and counted under the grid. A keg can have one open loan at a time, and the history of past loans stays.
- **Keg details.** Click a keg's name for its fill history (newest first) and its loans.
- **Manage kegs.** Add, edit, reorder (arrow buttons) and retire kegs. Retiring keeps the history, warns if the keg still has beer, is on loan or is on a tap, and a retired keg shows greyed while it has beer in view.
- **Tap board.** Every tap, grouped by location, with what is pouring (beer, style, keg, since when) and a queue of what comes next, each queued beer marked *planned*, *fermenting*, *ready* or *not scheduled* from the brew calendar. Queue a beer, reorder the queue, remove from it.
- **Put a keg on a tap.** Drag a keg from the Kegs panel onto a tap, or use **Put keg on…** on the tap, which needs no dragging. A tap that already has a keg, or a keg that is on another tap, is asked about first and then replaced or moved. If the keg's beer is first in the tap's queue, it leaves the queue in the same step, and the toast says so. Taking a keg off, and every other change, is undoable.
- **Tap history.** Each tap shows what has been on it, newest first. Retiring a tap takes its keg off and clears its queue in one step, and the history stays.
- **Manage taps.** Add, edit, move between locations, reorder (arrow buttons), retire and restore taps, and edit the lists of **locations** and **tap types** (Normal, Side pour, Beer engine and Flow control are there from the start).
- **Undo, redo and history** work on both screens (Ctrl+Z and Ctrl+Shift+Z, or the toolbar), with a history drawer for each in plain words ("Put Winter Stout (Keg 07) on Tap 2").
- Kegs, fills, loans, taps, locations, types, assignments and queues are in the JSON export and restored by import, exactly.
- Deleting a brew that has been kegged now needs a confirmation of its own (`force`): the fills keep the beer's name, and any queue items for it are removed. Both are undone with the delete.

**For developers**

- Eight new tables (migration `KegsAndTaps`): `keg`, `keg_fill`, `keg_loan`, `tap_location`, `tap_type`, `tap`, `tap_assignment`, `tap_queue_item`. The database enforces the invariants: one open loan per keg, one open assignment per tap and per fill (partial unique indexes), a deferrable `(tap, position)` order for queues so a reorder can renumber inside one transaction, names unique among active rows, Monday weeks, a fill needing a brew or a label, and `emptied` meaning exactly that an emptied week is set.
- 47 new endpoints (keg grid, kegs, fills, loans, tap board, taps, locations, types, queues). `docs/openapi.json` and the generated TypeScript client are updated.
- `Platform/Rows` is new shared code: a snapshot mapper built from an entity's properties, one undo handler and one export table that every stage 2 table uses. A future module with plain tables can use them too and only needs to say how its rows are named and what must block an undo.
- The frontend has a shared `createCommandSession` (undo and redo stacks, toasts, one place that runs a command), used by both new screens. The brew calendar still has its own, because it also does optimistic updates.
- Tests: 273 backend unit (was 209), 255 integration (was 145), 558 frontend (was 384), 35 end to end (was 20, including touch on the tablet project).

**Differences from the design documents** (decided while building, worth a look)

| Design | What was built | Why |
|--------|----------------|-----|
| Keg and tap lists reorder by dragging | Arrow buttons only, as for fermenters | One reliable way that also works with a keyboard and touch. |
| Splitting a batch across kegs has a dialog | The API and its undo are built (`POST /api/brews/{id}/keg-fills`), with no screen yet | The plan lists the split under the backend. The fill dialog records one fill at a time, which covers it by repeating. |
| A queue item's date and notes can be edited | Possible through the API; the screen sets the date when the beer is queued | Keeps the tap card small. Remove and queue again to change it. |
| A fill's emptied week is not constrained | `emptied` exactly when an emptied week is set, and neither expected nor emptied week may be before the fill week | Without it a fill could be "emptied" with no week, and the grid could not draw it. Choosing **emptied** with no date uses this week. |
| A mid-week date is a 400 | The screens snap any date to its Monday and say which week | Matches how weeks work elsewhere; the API still refuses a non-Monday (`NOT_A_MONDAY`). |
| Importing an export from before stage 2 leaves the new tables empty | Same, which includes the four standard tap types | An import is a full replace, so the types come back only if the file has them. Add them again under Manage taps. |
| A `KEG_RETIRED`, `LOCATION_RETIRED`, `TYPE_RETIRED` or `LOAN_ALREADY_RETURNED` error | Added to the catalogue (not in the first draft) | Each is a situation the screens needed a stable code for. |

## Stage 1: Brew calendar and fermenters

**What you can do now**

- Plan brews on a weekly grid. Rows are fermenters, columns are ISO weeks (W53 then W01 across the new year is handled), and each brew is a coloured block.
- Drag a block to move it, drag either edge to resize it, drag across empty weeks to start a new brew, or drag a brew from the **Unscheduled** tray onto the grid. Everything snaps to whole weeks and **Esc** cancels a drag.
- Every drag has a non-drag equivalent: click or tap a block for the editor, use the arrow keys on a focused block (left and right move a week, up and down change fermenter, Shift with left and right changes the length, Delete removes it), or tap a block on a touch screen for an action bar with week, fermenter and length buttons.
- Overlaps are warned about, never blocked. Overlapping brews stack in sub-lanes, get an amber dashed outline and a warning icon, appear in a toast with Undo, and are counted in the toolbar.
- Undo and redo (Ctrl+Z and Ctrl+Shift+Z, or the toolbar) work across several steps, for this session. The history drawer lists past changes in plain words, including those from earlier sessions.
- Add, edit, reorder and retire fermenters. Retiring keeps all history; a retired fermenter shows greyed while it has brews in view.
- Five ranges (12 weeks, month, quarter, half-year, year). The last one chosen is remembered in the browser.
- Brews and fermenters are in the JSON export and restored by import.

**For developers**

- New tables `fermenter` and `brew` (migration `Brews`): the slot is all or nothing, week dates must be Mondays, names are unique among active fermenters, all enforced by the database.
- 14 new endpoints (calendar, fermenters, brews). `docs/openapi.json` and the generated TypeScript client are updated.
- The API now rejects numbers sent as JSON strings, so the contract says plainly `integer` or `number`.
- Choice made for stage 1: **no UI component library**. The calendar is custom either way, and the few other surfaces (dialog, toast, side panel, colour picker) are small components over the Lager Slate tokens, which avoids fighting a library's own theme. The **chart library** is still to be chosen, before stage 5.

**Differences from the design documents** (decided while building, worth a look)

| Design | What was built | Why |
|--------|----------------|-----|
| Fermenters reorder by dragging a handle, with arrows as the alternative | Arrow buttons only | Keeps one reliable way that also works with a keyboard and touch. A drag handle can be added later. |
| Setting a Brewfather id before stage 3 returns `NOT_AVAILABLE_YET` | A generic 400, because the field is not in the request at all yet | Unknown request properties are already rejected. The field arrives in stage 3. |
| `DELETE /api/brews/{id}` takes `force=true` | Done in stage 2 | It only matters once keg fills exist. |
| The calendar fetches a margin of weeks either side | Exactly the visible range | The range already includes every brew that overlaps it. A margin can be added if scrolling feels slow. |
| The calendar response lists `unscheduledCount` | Also lists the unscheduled brews themselves (`unscheduled`) | The tray needs them, and it saves a second request. |
| Esc or the close button with unsaved editor changes keeps the edit | Same for an existing brew. A brand-new brew that was never saved is discarded | There is nothing to keep until it has been created. |

**Bugs found by the tests while building, and fixed**

- Undoing two commands in a row was refused, because the first undo rewrote the row's `updated_at`. The check now ignores that field. (Found by the browser tests; there are now integration tests for several undos and redos in order, for brews and for fermenters.)
- Audit snapshots held Guid values while the stored copies are text, which would have made every undo look stale. Snapshots now hold text ids only.
- An import that breaks a database rule (for example a brew pointing at a fermenter that is not in the file) now returns a clear `IMPORT_INVALID` instead of a server error, and still changes nothing.

## Stage 0: Foundation

The compose stack, API and app skeletons, settings, the command pipeline with audit log and undo, versioned JSON export and import, the Lager Slate theme with light, dark and system modes, and CI with every test level.
