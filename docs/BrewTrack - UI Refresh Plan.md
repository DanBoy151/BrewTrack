# BrewTrack - UI Refresh Plan

Version: 1.0 (approved)
Date: 2026-12-11
Chosen direction: Option A, "Control Room".
Mockups: https://claude.ai/artifact/NLtEuq7yweig4ZPrcGxsjS (private). Page "Home" has desktop, tablet and phone. Page "Other screens" has the proposals. All data in them is sample data.

## 1. Design principles

1. **Use the width.** A main column plus a context column, collapsing to one column when narrow.
2. **One header per screen:** title, one line of context, the main action at the top right.
3. **One toolbar** for dates, ranges, filters and undo.
4. **Summary tiles** only where a number changes what you do.
5. **Same parts everywhere:** card, stat tile, chip, segmented control, keg glass.
6. **Touch first:** controls at least 44 px, nothing that needs hover or drag only.
7. **Same theme:** Lager Slate colours (light and dark) and the current fonts.

Nothing that works today is removed. Controls not drawn in a mockup (Show retired, Show hidden, drift review, overlap count, Redo, Clear) stay, in the toolbar.

## 2. Navigation and breakpoints

| Width | Navigation | Layout |
|-------|------------|--------|
| 1200 px and up | Sidebar, 208 px, with labels | Main and context columns |
| 700 to 1199 px | Icon rail, 80 px, short labels | Two columns in landscape, one in portrait |
| Under 700 px | Bottom bar: Home, Brews, Kegs, Taps, More | One column; "Needs attention" comes first |

The theme switch moves to the sidebar foot (and the More sheet on phones). The reminder count stays on Reminders.

## 3. Home screen

| Part | Source (all in today's `/api/dashboard`) |
|------|------------------------------------------|
| Summary tiles | Tap board, calendar, keg loans, competition deadlines |
| Fermenter timeline | Calendar brews and fermenters; readings from the batch linked to each brew |
| Taps | Tap board and kegs due to run out. A fill level shows only once a scale reports the amount left (the KegKing adapter, a later phase) |
| Needs attention | Overdue loan, keg empty soon, reading 7 or more days old, empty tap with a queue |
| Competitions | Brewer of the Year and deadlines |

- No API change is expected. The new work is in the web app.
- "Plan a brew" and "Fill a keg" open the owning screen with its dialog already open. The home screen stays read-only.
- Fermenting batches that are not on the calendar are listed under the timeline, so none are lost.
- The Brewfather warning, per-widget failure messages and version number stay.

## 4. Other screens

| Screen | Proposed change | New behaviour |
|--------|-----------------|---------------|
| Brew calendar | Header and single toolbar; taller rows; deadline row; unscheduled brews in a side panel on desktop | Side panel from 1440 px, where 12 weeks still fit beside it; the toggled tray stays below that |
| Kegs | Summary tiles; clearer bars; status chips beside each keg | Filter: All, On tap, Full, Empty, Loaned |
| Taps | Cards with the beer colour (a keg glass once a scale reports levels); one main button, the rest under "⋯"; keg tray on the right | Take off and History move into the menu |
| Competitions | Dates as a five-step strip; entries as rows; tally and Brewer of the Year on the right | Strip marks dates done and next |
| Order planner | Summary tiles; brews on the left, ingredients on the right | Tiles count short, to check, enough |
| Brewfather | Filter chips; list with the batch detail beside it | Detail sits beside the list on wide screens |
| Ingredient usage (not drawn) | Same header and toolbar; table beside the chart | None |
| Reminders (not drawn) | Grouped cards with a date badge | None |
| Settings (not drawn) | Grouped cards (General, Calendar, Competitions, Planning, Data) in two columns | None |

Dialogs and editors keep their current content and pick up the new card and button styling.

## 5. Stages

Each stage is one pull request, and the app is usable after each.

| Stage | Content | Main risk |
|-------|---------|-----------|
| 0. Shell and shared parts | Sidebar, rail, bottom bar, More sheet; shared components | Touches every screen; drawers and dialogs must still sit above the navigation |
| 1. Home | The new home screen | Existing home tests change |
| 2. Brew calendar and Kegs | As in section 4 | Drag, resize and sticky columns |
| 3. Taps and Competitions | As in section 4 | Drag a keg onto a tap |
| 4. Planner, Brewfather, Ingredients | As in section 4 | Wide tables on phones |
| 5. Reminders, Settings, finish | Remaining screens, dark theme pass, UI design doc and release notes | Missed states (empty, loading, error) |

## 6. Testing

- Every stage: `npm test`, `npm run lint`, `npm run typecheck`, and the Playwright suite.
- Expected test updates: `AppShell.test.ts` and the e2e smoke and foundation tests look for the "BrewTrack" heading; `dashboard.spec.ts` looks for the five widgets and the "Fermenting beers" list.
- Tests that press controls which move (for example "Take off" on a tap card) will need to open the menu first.
- Must keep passing unchanged where possible: calendar layout tests (grid fills the screen, resizable name column, menus on top) and tablet touch tests.
- Add a phone-size Playwright project in stage 0.
- Check each screen by eye at 390, 834, 1180 and 1440 px, light and dark.

## 7. Decisions (2026-12-11)

1. **Needs attention** stays as drawn, with no action buttons.
2. **Branch:** the order planner is merged into `main`; each stage branches from `main`.
3. **Other screens:** the proposals in section 4 stand.

## 8. Progress

| Stage | State |
|-------|-------|
| 0. Shell and shared parts | Built on `ui-stage-0-shell` |
| 1. Home | Merged |
| 2. Brew calendar and Kegs | Merged |
| 3. Taps and Competitions | Merged |
| 4. Order planner, Brewfather, Ingredient usage | Merged |
| 5. Reminders, Settings, finish | Built on `ui-stage-5-finish` |

Found in stage 0: on touch screens the menu button on a 1 or 2 week brew block could take a tap meant for the middle of the block (already so on phones). On those short blocks it now sits at the edge.
