# BrewTrack - Release Notes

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
