# BrewTrack - Release Notes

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
| `DELETE /api/brews/{id}` takes `force=true` | Not yet | It only matters once keg fills exist (stage 2). |
| The calendar fetches a margin of weeks either side | Exactly the visible range | The range already includes every brew that overlaps it. A margin can be added if scrolling feels slow. |
| The calendar response lists `unscheduledCount` | Also lists the unscheduled brews themselves (`unscheduled`) | The tray needs them, and it saves a second request. |
| Esc or the close button with unsaved editor changes keeps the edit | Same for an existing brew. A brand-new brew that was never saved is discarded | There is nothing to keep until it has been created. |

**Bugs found by the tests while building, and fixed**

- Undoing two commands in a row was refused, because the first undo rewrote the row's `updated_at`. The check now ignores that field. (Found by the browser tests; there are now integration tests for several undos and redos in order, for brews and for fermenters.)
- Audit snapshots held Guid values while the stored copies are text, which would have made every undo look stale. Snapshots now hold text ids only.
- An import that breaks a database rule (for example a brew pointing at a fermenter that is not in the file) now returns a clear `IMPORT_INVALID` instead of a server error, and still changes nothing.

## Stage 0: Foundation

The compose stack, API and app skeletons, settings, the command pipeline with audit log and undo, versioned JSON export and import, the Lager Slate theme with light, dark and system modes, and CI with every test level.
