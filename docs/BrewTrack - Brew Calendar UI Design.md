# BrewTrack - Brew Calendar UI Design

Version: 0.1 (draft for review)
Date: 2026-11-12
Scope: the brew calendar and fermenter management (roadmap step 1). The keg grid (step 2) and competition layer (step 4) reuse the same `WeekGrid`, and are only covered where they affect it.
Inputs: `Brewtrack - Overview.md` (Brew Tracking), `BrewTrack - Question Log.md` (B1–B12, G2, G9, G10, V13), `BrewTrack - Data Model.md` (sections 4 and 10).

Wireframes are ASCII and show layout and behaviour, not final styling.

---

## 1. Goals

From the overview: "easy to use, drag and drop, simple UI to allow for adding, removing and editing brews and their tagged fermenter, adding and removing fermenters, viewing historical and future brews."

| Goal | Design response |
|------|-----------------|
| Replace the spreadsheet's colour-block feel | A week grid with one coloured block per brew, rows are fermenters. |
| Frequent rearranging (shorten, lengthen, move, swap fermenter) | Drag to move, drag an edge to resize, snapping to whole weeks. Every edit is one undoable command. |
| Works on desktop, tablet and phone | Drag is never the only way. Every drag has a tap-based equivalent (section 7). |
| Warn, never block (B5) | Overlaps are shown clearly and the save still succeeds. |
| Past and future in one place (B8) | One continuous, scrollable timeline. Done brews stay in place. |
| Light and dark (G10) | Colour tokens for both themes. Brew colours are user data, text colour adapts. |

---

## 2. Screen Inventory

| Screen / surface | Purpose |
|------------------|---------|
| **Calendar** (main) | The week grid with toolbar, fermenter rows and brew blocks. |
| **Brew editor** | Create or edit one brew. Side panel on wide screens, bottom sheet on phones. |
| **Unscheduled tray** | Brews that have no calendar slot (for example created from a Brewfather batch). Drag onto the grid to schedule. |
| **Fermenter manager** | Add, edit, reorder and retire fermenters. |
| **Change history drawer** | The audit log filtered to brews and fermenters, with undo of recent commands. |
| **Layer menu** | Show or hide layers: Brews, Competition deadlines (step 4). |

---

## 3. Main Calendar Layout (desktop)

```
┌──────────────────────────────────────────────────────────────────────────────────────────────┐
│ ☰ BrewTrack      Brews  Kegs  Taps  Competitions  Ingredients  Dashboard      ☀/☾  ⚙         │
├──────────────────────────────────────────────────────────────────────────────────────────────┤
│ ⚠ Brewfather unreachable, showing data from 2 hours ago                      [Refresh now]   │  ← only when a provider is down
├──────────────────────────────────────────────────────────────────────────────────────────────┤
│ [Today] [◀] [▶]   Nov 2026 – Jan 2027      Range: (12 wks)(Month)(Quarter)(Half)(Year)        │
│ [＋ New brew]  [Fermenters…]  [Layers ▾]  [Unscheduled (2)]            [↶ Undo] [↷ Redo] [🕘]  │
├────────────────┬─────────────────────────────────────────────────────────────────────────────┤
│                │ Nov 2026                    │ Dec 2026                    │ Jan 2027          │
│  Fermenter     │ W45  W46  W47  W48  W49 │ W50  W51  W52  W53  W01  W02 │ ...                │
│                │ 2    9    16   23   30  │ 7    14   21   28   4    11  │                    │
├────────────────┼─────────────────────────────────────────────────────────────────────────────┤
│ Conical 1      │  ▓▓▓▓ West Coast IPA ▓▓▓▓▓▓▓▓▓│                ░░░ Stout ░░░░░░░░░░░░       │
│ 60 L  🌡 ⏚      │                  ▲today                                                       │
├────────────────┼─────────────────────────────────────────────────────────────────────────────┤
│ Conical 2      │        ▒▒▒▒ Pilsner ▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒▒                                     │
│ 30 L  🌡        │                                                                              │
├────────────────┼─────────────────────────────────────────────────────────────────────────────┤
│ Bucket A       │  ███ Saison ███          ⚠ ▓▓ Pale Ale ▓▓  (overlaps Saison)                │
│ 25 L           │                                                                              │
├────────────────┼─────────────────────────────────────────────────────────────────────────────┤
│ ▒ Old keg-fer… │  (retired – greyed, no new brews)                                            │
├────────────────┼─────────────────────────────────────────────────────────────────────────────┤
│ ＋ Add fermenter                                                                              │
└────────────────┴─────────────────────────────────────────────────────────────────────────────┘
 🌡 = temperature controlled   ⏚ = pressure capable
```

### 3.1 Regions

| Region | Behaviour |
|--------|-----------|
| **Provider banner** | Appears only when Brewfather (or another provider) is down. Pushes the page down, never covers the grid. Global, shared across all screens (G2, I8). |
| **Toolbar** | Navigation (Today, previous, next, and the visible date span), range switch, actions, undo/redo and history. |
| **Week header** | Two rows. Top: month label, spanning its weeks. Bottom: ISO week number (`W46`) over the Monday date. The current week is highlighted. Week-year edges are labelled correctly (W53 then W01). |
| **Fermenter column** | Sticky on horizontal scroll. Shows name, capacity and small icons for temperature control and pressure. Menu on hover or long-press: edit, retire, move up or down. |
| **Grid body** | One row per fermenter. Vertical gridlines per week, a stronger line at each month start, and a "today" line. |
| **Retired fermenters** | Shown greyed only if they have brews in the visible range. Otherwise hidden. A "Show retired" toggle in the Fermenters menu overrides this. |
| **Add fermenter row** | Inline shortcut that opens the fermenter manager at a new row. |

### 3.2 Range switch (B7)

| Range | Weeks shown | Column width (desktop) | Step for ◀ ▶ | Block label |
|-------|-------------|------------------------|--------------|-------------|
| **12 weeks** (default) | 12 | Fills the width, minimum 64 px | 4 weeks | Name, style, duration |
| **Month** | The weeks touching the current calendar month | Fills the width | 1 month | Name, style, duration |
| **Quarter** | 13 | Fills the width, minimum 48 px | 1 quarter | Name |
| **Half-year** | 26 | 32 px, scrolls horizontally if needed | 1 half-year | Name, truncated |
| **Year** | 52 or 53 | 20 px, scrolls horizontally | 1 year | Name truncated, full text on hover or tap |

- The window starts so that **"today" is about one third in** by default, which shows a little history and mostly future. Pressing **Today** re-centres on it.
- The last range chosen is remembered in the browser. The default for a fresh browser is the setting `calendar.default_range`.
- Blocks narrower than about 3 characters show only the colour, with a tooltip. Block text colour switches between black and white by contrast against the brew colour.

---

## 4. Brew Blocks

```
 ┌────────────────────────────────────┐
 │▌ West Coast IPA            4 wks ⋮ │   ← body: drag to move
 │▌ American IPA                      │▐  ← right edge handle: drag to resize
 └────────────────────────────────────┘
  ↑ left edge handle: drag to change start (keeps end fixed)
```

| Element | Behaviour |
|---------|-----------|
| **Body** | Click or tap selects and opens the editor. Drag moves. |
| **Left and right edge handles** | Drag to resize. The left handle changes start week and duration while keeping the end week. The right handle changes duration only. Minimum duration is 1 week. |
| **Label** | Name on the first line, style and duration beneath, when the block is wide enough. |
| **Overflow menu (⋮)** | Edit, duplicate, move to unscheduled, delete. |
| **Done brews** | Same block, slightly desaturated, because a brew is "done" once its end week is in the past (Data Model 4.2). |
| **Brewfather tag** | A small tag icon appears once a batch or recipe is linked (step 3). It is absent in step 1. |
| **Competition markers** (step 4) | Small flags on the week of each deadline, pinned to the top of the grid, not inside fermenter rows. |

### 4.1 Overlap display (B5)

Overlap is a warning, not a block, and it must not rely on colour alone.

- When brews overlap in a fermenter, they are **stacked in sub-lanes** within that row, so both stay fully visible and clickable. The row grows taller to fit, and shrinks again when the overlap is removed.
- Each overlapping block gets an **amber outline and a ⚠ icon**. The tooltip and the editor say what it overlaps: "Overlaps *Saison* in Bucket A (W47–W48)".
- A **toast** appears immediately after the edit that created the overlap: "⚠ Pale Ale overlaps Saison in Bucket A · [Undo]".
- A small **warning count** appears in the toolbar ("2 overlaps"), and clicking it scrolls to the first one.

### 4.2 Colours (B6)

- New brews are **auto-assigned** the next colour from a 12-colour palette that is distinct from its neighbours, tuned to keep text legible in both themes.
- In the editor, the colour swatch opens a **standard colour picker popup**, with the palette as quick choices and a free hex input. There is no link to beer style or any rule.
- The stored colour is never altered per theme. Only the text and outline colours adapt.

---

## 5. Interactions

### 5.1 Creating a brew

Three ways, all ending in the editor with sensible defaults:

1. **＋ New brew** in the toolbar: opens the editor with no slot set, and the brew goes to the Unscheduled tray if saved that way.
2. **Click an empty week cell** in a fermenter row: opens the editor pre-filled with that fermenter and week.
3. **Drag across empty cells** in a row: the dragged range becomes the start week and duration. On release the editor opens.

Default duration when none is dragged: the setting `calendar.default_duration_weeks` (new, default **3**). New brew name defaults to "New brew", with the name field focused and selected.

### 5.2 Moving and resizing

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Pressed: pointer down on block
    Pressed --> Dragging: moved > 4 px (mouse)<br/>or held 300 ms then moved (touch)
    Pressed --> Selected: released without moving
    Dragging --> Dragging: pointer move<br/>update ghost, snap to week and row
    Dragging --> Committed: pointer up on valid cell
    Dragging --> Idle: Esc or pointer up outside grid
    Committed --> Idle: send MoveBrew / ResizeBrew command
    Selected --> Idle: click elsewhere
```

While dragging:

- A **ghost block** snaps to the nearest whole week and the row under the pointer. The original block stays faint in place until the drop.
- The target week range and fermenter appear in a small label near the pointer ("W48–W51 · Conical 2").
- If the ghost would overlap another brew, it takes the amber outline immediately, so you know before dropping.
- Dropping on a **retired fermenter** is not allowed (the row shows a "not allowed" cursor).
- The grid **auto-scrolls** horizontally and vertically when the pointer is near an edge.
- **Esc** cancels the drag.

On drop the client sends a command (see section 9), updates the UI **optimistically**, and rolls back with an error toast if the server rejects it.

### 5.3 Editing, removing and duplicating

- **Edit:** click or tap a block, or press Enter on a focused block, to open the editor.
- **Delete:** from the block menu, the editor, or the Delete key. No confirmation dialog, because the action is undoable. The toast offers **Undo**. A brew that has keg fills asks for confirmation first (Data Model 7.1).
- **Duplicate:** copies the brew with the same fermenter, placed in the next free weeks after the original. Useful for repeat brews.
- **Move to unscheduled:** clears the slot but keeps the brew (it appears in the tray).

### 5.4 Undo, redo and history (B11, V13)

- **↶ Undo** and **↷ Redo** buttons in the toolbar, plus Ctrl/Cmd+Z and Ctrl/Cmd+Shift+Z. They are disabled when nothing is available.
- Each toast carries an inline **Undo** for the command just made.
- The undo stack covers **this session only**. After a reload the buttons start empty.
- The **🕘 history drawer** lists past commands from the audit log, newest first ("Moved *Pale Ale* from Bucket A W47 to Conical 2 W48"), including those from earlier sessions. It is read-only apart from undoing recent commands made in this session.
- If a row has changed since (for example edited on another device), undo is refused with the message "This brew was changed elsewhere. Reload to see the latest."

---

## 6. Brew Editor

Desktop and tablet landscape: a **right-hand side panel**, so the calendar stays visible and the block you are editing is highlighted. Phone and tablet portrait: a **bottom sheet** covering most of the screen.

```
┌─ Edit brew ──────────────────────────── ✕ ┐
│ Name        [ West Coast IPA            ] │
│ Style       [ American IPA              ] │
│ Colour      [■ #3A86FF ▾]   (palette ▪▪▪▪▪▪) │
│                                           │
│ Fermenter   [ Conical 1               ▾ ] │
│ Start week  [ ◀  W46 · Mon 9 Nov 2026 ▶ ] │
│ Duration    [ − ]  4 weeks  [ ＋ ]          │
│ Ends        W49 · Sun 6 Dec 2026  (package by) │
│ Volume      [ 23 ] L                      │
│                                           │
│ ⚠ Overlaps Saison in Bucket A (W47–W48)   │  ← only when relevant
│                                           │
│ Notes       [                           ] │
│                                           │
│ Brewfather  (available after step 3)      │
│                                           │
│ [Delete]   [Duplicate]        [Done]      │
└───────────────────────────────────────────┘
```

| Field | Type and rules |
|-------|----------------|
| Name | Required. |
| Style | Free text (data model). |
| Colour | Swatch that opens the picker popup. |
| Fermenter | Dropdown of active fermenters, plus "Unscheduled" (no slot). Retired fermenters are not offered. |
| Start week | Week stepper (◀ ▶) and a week picker. Shows ISO week and the Monday date, and cannot hold a non-Monday date. |
| Duration | Stepper, minimum 1 week. |
| Ends | Read-only, derived. Labelled "package by" (V20). |
| Volume | Optional, in the display unit (litres or gallons). |
| Overlap notice | Live, updates as slot fields change. |
| Notes | Multi-line. |
| Brewfather | Placeholder row in step 1. In step 3 it becomes a batch picker and a recipe picker (one each, V15). |

Behaviour:

- **Changes apply live** on the calendar (a preview), and are committed as one command when you press **Done** or close the panel. **Esc or ✕ with unsaved changes** keeps the edit (it was already applied as one pending change) unless you press **Cancel changes**, which reverts. This avoids a "discard?" dialog on the common path.
- Setting Fermenter to Unscheduled clears start week and duration (the all-or-nothing rule). Choosing a fermenter again asks for a start week, defaulting to the current week.

---

## 7. Touch, Tablet and Phone

Drag and drop cannot be the only way to edit. Every drag has a tap-based alternative.

### 7.1 Touch dragging

| Rule | Reason |
|------|--------|
| A touch on a block does **not** start a drag immediately. It must be held for about **300 ms** (the block lifts with a haptic or visual cue), then it can be dragged. | A quick swipe must scroll the calendar, not move a brew. |
| Touch on a **resize handle** starts a resize immediately, and handles have a larger hit area (at least 44 px) on touch devices. | Handles are the only touch target for resizing. |
| Dragging near an edge **auto-scrolls**. | Reaching other weeks without dropping. |
| A two-finger gesture always scrolls. | Prevents accidents. |

### 7.2 Tap-based alternatives (always available)

Tapping a block **selects** it and shows an **action bar** pinned to the bottom of the screen:

```
┌──────────────────────────────────────────────────┐
│ West Coast IPA · Conical 1 · W46–W49             │
│ [◀ Week] [Week ▶] [▲ Fermenter] [▼ Fermenter]    │
│ [− Shorter] [＋ Longer]      [Edit] [Delete]      │
└──────────────────────────────────────────────────┘
```

- **◀ Week / Week ▶** moves the whole block one week earlier or later.
- **▲ / ▼ Fermenter** moves it to the previous or next active fermenter.
- **Shorter / Longer** changes the duration by one week (the end moves).
- Each press is one undoable command, and the overlap warning updates immediately.
- The same actions are available as buttons on desktop in the editor.

### 7.3 Phone layout

- Portrait: the **fermenter column is sticky** and narrow (name truncated, tap for details). The grid scrolls horizontally, with a minimum column width of 56 px for the 12-week range.
- The toolbar collapses: range switch becomes a dropdown, secondary actions go into a ⋯ menu, and Undo/Redo stay visible.
- The editor is a **bottom sheet** that can be dragged up for full screen.
- Landscape phone and tablet use the desktop layout with a narrower side panel.
- Minimum touch target is 44×44 px for all buttons and handles.

---

## 8. Fermenter Management

Opened from **Fermenters…** in the toolbar, a row's menu, or **＋ Add fermenter**. A modal on desktop, a full screen on phone.

```
┌─ Fermenters ───────────────────────────── ✕ ┐
│ ⠿ Conical 1    conical   60 L  🌡 ⏚   [Edit] [Retire] │
│ ⠿ Conical 2    conical   30 L  🌡      [Edit] [Retire] │
│ ⠿ Bucket A     bucket    25 L          [Edit] [Retire] │
│ ─ Retired ─────────────────────────────────── │
│   Old keg-fermenter  keg  19 L   [Restore]     │
│ [＋ Add fermenter]                              │
└────────────────────────────────────────────────┘

 Edit: Name [      ]  Type [      ▾ suggestions]  Capacity [   ] L
       [ ] Pressure capable   [ ] Temperature controlled
```

- **Reorder** by dragging the ⠿ handle, with ▲▼ buttons as the touch and keyboard alternative. The order is the calendar's row order.
- **Retire** keeps all history. If the fermenter has brews in the future, a dialog lists them and offers to continue anyway (they stay in place with a warning) or cancel.
- **Restore** brings a retired fermenter back to the active list.
- There is no permanent delete (Data Model section 1).

---

## 9. Frontend Components and Commands

### 9.1 Components

| Component | Responsibility |
|-----------|----------------|
| `BrewCalendarPage` | Loads the range, fermenters and brews, owns the toolbar state and selection. |
| `WeekGrid` (shared) | Renders week columns, rows and layers. Converts pixels to week and row. Knows nothing about brews. |
| `BrewLayer` | Draws brew blocks in fermenter rows, computes sub-lanes for overlaps. |
| `BrewBlock` | One block, with edge handles, label and menu. |
| `FermenterRowHeader` | Sticky name, icons, menu. |
| `DragController` | Pointer-events state machine (section 5.2), handles mouse, touch and pen. |
| `BrewEditorPanel` | Side panel or bottom sheet (section 6). |
| `BlockActionBar` | Touch action bar (section 7.2). |
| `UnscheduledTray` | List of unscheduled brews, draggable onto the grid. |
| `FermenterManager` | Section 8. |
| `UndoBar`, `HistoryDrawer` | Undo/redo buttons and the audit log view. |
| `RangeSwitcher` | The five ranges and the navigation step. |

### 9.2 Commands (client to server, each undoable)

| UI action | Command | Effect |
|-----------|---------|--------|
| Drag body, or Week/Fermenter buttons | `MoveBrew` | Changes `fermenter_id` and `start_week`. |
| Drag a handle, or Shorter/Longer | `ResizeBrew` | Changes `start_week` and/or `duration_weeks`. |
| Create | `CreateBrew` | Inserts a brew, with or without a slot. |
| Editor Done | `UpdateBrew` | Changes the edited fields in one command. |
| Delete | `DeleteBrew` | Soft-deletes. |
| Duplicate | `DuplicateBrew` | Inserts a copy in the next free weeks. |
| Move to unscheduled | `UnscheduleBrew` | Clears the slot. |
| Fermenter manager | `CreateFermenter`, `UpdateFermenter`, `ReorderFermenters`, `RetireFermenter`, `RestoreFermenter` | |

Every command returns the changed rows and any **warnings** (overlaps), so the UI can show them without a second request.

### 9.3 Data loading

- One request returns fermenters (including those retired within the range) and brews overlapping the visible range (Data Model 4.4). Switching range or navigating refetches.
- A small margin of weeks either side is fetched, so scrolling a little feels instant.
- The calendar needs only the local database, so it keeps working when Brewfather is down.

---

## 10. States and Edge Cases

| State | Behaviour |
|-------|-----------|
| **No fermenters yet** | Empty state with a single clear action: "Add your first fermenter". The grid is hidden until one exists. |
| **No brews in range** | Normal grid, with a hint line: "Click a week or drag to plan a brew". |
| **Loading** | Skeleton rows keep the layout stable. |
| **Server error** | Inline banner with Retry. An edit that failed is rolled back with a toast that says why. |
| **Edit conflict** | "This brew was changed elsewhere", with a Reload button (Data Model section 1, concurrency). |
| **Year boundary** | Week headers show W52, W53 (when present), then W01 with the year label change (Architecture 6.5). |
| **Brew with no slot** | Appears only in the Unscheduled tray. The tray count shows in the toolbar. |
| **Brew in a retired fermenter** | Shown in the greyed row with a ⚠ icon on future brews. |
| **Very long names** | Truncated with an ellipsis, full name in the tooltip and editor. |

---

## 11. Accessibility

- The grid uses ARIA `grid` semantics: rows are fermenters, columns are weeks, and blocks are focusable.
- **Keyboard:** Tab moves through blocks in reading order. With a block focused: Enter opens the editor, **←/→** move one week, **↑/↓** change fermenter, **Shift+←/→** change duration, Delete removes, Ctrl/Cmd+Z undoes. Each keypress is a normal undoable command.
- Changes are announced to screen readers ("Pale Ale moved to Conical 2, weeks 48 to 51. Warning: overlaps Saison").
- Overlap, done and retired states use **icons and text as well as colour**.
- Colour pairs are contrast-checked (WCAG AA) in both themes, and focus rings are always visible.
- Respect `prefers-reduced-motion`: no animated block movement.

---

## 12. Theming

- Surfaces, gridlines, headers and text use design tokens with light and dark values. The default follows the system setting, and the toggle overrides it (G10).
- Brew colours are user-chosen and constant across themes. Block text switches between black and white for contrast, and a thin outline keeps blocks visible against the background in dark mode.
- The "today" line and highlighted week use the accent token, not a brew colour.

---

## 13. Decisions Made Here That Are Worth a Look

I chose these without a direct answer from you. Reply only if you disagree.

| Ref | Choice | Why |
|-----|--------|-----|
| U1 | Overlapping brews stack in **sub-lanes** within the row, instead of drawing on top of each other. | Both stay visible and draggable, and the row heightens only when needed. |
| U2 | The editor is a **side panel** on wide screens and a **bottom sheet** on narrow ones, not a modal. | You can see the calendar while editing. |
| U3 | **Delete has no confirmation**, only an Undo toast (except for brews with keg fills). | Fast for frequent rearranging, and safe because of undo. |
| U4 | A new brew defaults to **3 weeks** (new setting `calendar.default_duration_weeks`). | A starting point for click-to-create. |
| U5 | Touch drag needs a **300 ms hold**, and a tap action bar gives week, fermenter and duration buttons. | Keeps scrolling usable on phones and gives a non-drag path. |
| U6 | The visible window starts with **"today" about one third in**. | Shows some history, but mostly what is coming. |
| U7 | Editor changes preview live and commit as **one command** on Done. | One undo step per editor session. |
| U8 | The **Unscheduled tray** holds brews without a slot (such as those created from a Brewfather batch, V14). | Gives them a visible home and a way onto the calendar. |
| U9 | Retired fermenters appear **only when they have brews in view**, with a "Show retired" override. | Keeps the grid clean without hiding history. |
| U10 | **Duplicate** places the copy in the next free weeks of the same fermenter. | Repeat brews are common. |

---

## 14. Visual Design: Lager Slate (chosen 2026-11-12)

High-fidelity mockups (calendar, phone, fermenter manager, colour sheets) are on the canvas "BrewTrack High-Fidelity Designs". **Lager Slate** is the chosen scheme. Amber Ale and Hop Garden are dropped, so there is no scheme setting. The only appearance setting is `ui.theme` (`system`, `light`, `dark`).

| Token | Light | Dark | Use |
|-------|-------|------|-----|
| `bg` | `#F3F5F8` | `#0E131B` | Page background |
| `surface` | `#FFFFFF` | `#151C27` | Cards, panels, toolbar |
| `surface2` | `#E9EDF3` | `#1C2432` | Grid header, retired rows, footers |
| `line` | `#D8DEE8` | `#28313F` | Week gridlines, dividers |
| `lineStrong` | `#BCC6D6` | `#3C485B` | Month lines, input borders |
| `text` | `#131A24` | `#E8EDF5` | Body text |
| `muted` | `#55627A` | `#9FADC2` | Secondary text, icons |
| `accent` | `#1E5C85` | `#7DB7E3` | Primary buttons, today column, active nav |
| `onAccent` | `#FFFFFF` | `#08131F` | Text on accent |
| `accentSoft` | `#DCEAF5` | `#1B2E42` | Today highlight, selected nav, new-brew preview |
| `warn` | `#8A5A00` | `#F2C14E` | Overlap and warning text and icons |
| `warnBg` | `#FCEFC7` | `#3A2E0F` | Warning fills |
| `warnLine` | `#C98A00` | `#E0A93A` | Overlap dashed outline |
| `danger` | `#B3261E` | `#F28B82` | Delete |

- Brew colours are user data and do not change with the theme. The 12-colour starting palette is `#E9A23B`, `#F2D45C`, `#7DB87F`, `#4FA3A5`, `#3F6BB5`, `#D987A8`, `#D9772B`, `#A63D2F`, `#5B3A2E`, `#8A8F98`, `#7B5EA7`, `#C9B79C`. Block text is near-black (`#1A1410`) or white, whichever contrasts more.
- Fonts: Space Grotesk (600/700) for the wordmark and headings, Inter (400–700) for everything else, tabular figures in the calendar.
- Implementation: these are CSS custom properties on the app root, swapped by a `data-theme` attribute. The default follows `prefers-color-scheme`.
- The overlap warning always pairs `warn` with a dashed outline, an icon and text, so it never depends on colour alone.
- Every screen uses these tokens and the shared parts below. The layout of each screen is recorded in `BrewTrack - UI Refresh Plan.md`.

### 14.1 Screen layout (2026-12)

| Width | Navigation |
|-------|------------|
| 1200 px and up | Sidebar with labels |
| 700 to 1199 px | Icon rail |
| Under 700 px | Bottom bar, with "More" |

- Each screen has one page header (title, a line of context, actions) and, where it has dates or filters, one toolbar under it.
- Shared parts are in `src/web/src/shared/ui`: `PageHeader`, `StatTile`, `StatusChip`, `SegmentedControl`, `KegGlass`, `BaseDialog` and `FloatingMenu`.
- Anything fixed to the screen keeps clear of the navigation with the `--nav-left` and `--nav-bottom` variables.
- This replaces the top bar shown in the wireframe in section 3.
