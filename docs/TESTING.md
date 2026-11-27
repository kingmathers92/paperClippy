# Testing

## Automated

```powershell
dotnet restore PaperClippy.sln
dotnet build   PaperClippy.sln
dotnet test    PaperClippy.sln
```

- `PaperClippy.Core.Tests` (**253** tests; 75 of them cover tasks and Gem's task behaviour; the first 252 are confirmed passing on real xUnit on Windows) - placement geometry; the animation engine; personality; speech; `GemBrain` on a
  virtual clock; and, for tasks: validation and tag handling, due-date / overdue / today / upcoming rules (including the
  exact boundaries at midnight and at a due time), filtering, searching, all four sorts, manual re-ordering, wording, the
  service (create / update / complete / delete / reorder, UTC stamping, **local-time** queries across time zones, events,
  failures, a failing subscriber), UI preferences, Gem's task menu / reactions / overdue reminders, and **XAML sanity** (every
  XAML file well-formed; unique names; every handler and resource key exists).
- `PaperClippy.Infrastructure.Tests` (**39** tests) - migrations (fresh, incremental, rollback, newer-version refusal, damaged
  file); settings; and for tasks: field round-trips, restart persistence, update / complete / delete (tags cascade), ids never
  reused, manual order, due dates at the edges, awkward text and SQL-injection-style input, database CHECK constraints,
  **concurrent writers**, **concurrent read-then-write**, half-saved-task rollback, broken-database handling, the whole
  service-over-SQLite stack across a restart, **upgrading a previous-release database** (data kept, backup made and valid,
  retention, failed upgrade leaves the old data intact), and **the UI thread staying responsive while a database call waits**.

### What was actually run while building this milestone (in a Linux sandbox)

| Command / check | Result |
|---|---|
| `dotnet build src/PaperClippy.Core -warnaserror` | 0 warnings, 0 errors |
| All Core tests (the real test files, compiled unchanged against a small xUnit-compatible runner because real xUnit could not be restored) | **253 passed, 0 failed** (the first 252 were then also confirmed on real xUnit on Windows) |
| All Infrastructure tests (real source and tests, against **real SQLite 3.45** through a P/Invoke stand-in for `Microsoft.Data.Sqlite`, because the NuGet package could not be restored). **The first version of the stand-in was too lenient about null parameters and hid a real bug until Windows ran the tests; it now rejects them the way the real provider does.** | **39 passed, 0 failed** |
| Mutation checks: broke the code on purpose in 14 places (foreign keys off, deferred transactions, tags not cleared, no backup, no thread hop, quiet mode ignored, a renamed XAML handler, ...) | every break is caught by a test; **two were initially not caught**, which exposed missing tests (concurrent re-ordering, vertical off-screen placement), now added |
| C# compiler over all of `PaperClippy.App` | **no syntax errors**; only expected "WPF type not found" noise |

### Lessons from the first real build (kept so the same mistakes are not repeated)

1. **Well-formed XML is not valid XAML.** A wrong property element (`Setter.Template`) passes every XML check. `XamlSanityTests` now holds an explicit list of verified property elements.
2. **A stand-in must be at least as strict as the real thing.** Where it is more lenient it hides bugs. It is still not the real provider, so connection pooling, type conversions and some messages can differ.
3. **A green run on stand-ins is not a green build.** Treat the Windows build as the authority.

### What was NOT run (and why)

- `dotnet restore`, `dotnet build` and `dotnet test` on **`PaperClippy.sln`**: needs NuGet and Windows. **Not run.**
- **Real xUnit** and the **real `Microsoft.Data.Sqlite` package**: the tests above ran against stand-ins. Differences are
  possible in details such as provider quirks.
- **Anything in `PaperClippy.App`**: no WPF here, so no UI or integration tests. The manual checklists below cover it.

## Manual checklist - Milestone 3.2 To-Do Manager (Windows)

Nothing in `PaperClippy.App` has been built or run. Use a scratch folder (`$env:PAPERCLIPPY_DATA_DIR`) and go in order; stop at
the first failure and send me the message or a one-line description.

### 0. Build and tests
1. `dotnet restore`, `dotnet build`, `dotnet test` on `PaperClippy.sln`: clean build; **Core 253** and **Infrastructure 39** pass.
   (Infrastructure ran on the real `Microsoft.Data.Sqlite` for the first time in your build; that is how the null-parameter bug was found. The suppressed NU1903 advisory must not warn.)

### 1. The window opens and looks right
2. Tray -> **My Tasks**: the window opens with the sidebar (All Tasks, Today, Upcoming, Overdue, Completed), toolbar, an empty
   list with "No tasks yet..." and a **New task** button. Cream list, classic grey frame, no clipped text. Check at 100% and 150% scaling.
3. Click **My Tasks** again (and from Gem, and the tray repeatedly): **no second window**; the existing one comes to the front, even
   when minimised or behind another app.

### 2. Creating and editing
4. **New task** (or Ctrl+N): the editor opens with the cursor in Title. Type a title, press **Enter**: the task appears. That is the whole quick path.
5. Open **More details** and add notes, a due date (try the Today / Tomorrow / Next week buttons), a time (`17:30`), priority and tags (try the suggestion buttons). Save: all of it shows in the list.
6. Validation: blank title -> message under the field, window stays open with your text. Time `25:99` -> "Use 24-hour time". A time with no date -> message. 11 tags -> message.
7. Edit (double-click, Enter, or the Edit button): fields are filled in; save updates the same task (no duplicate).

### 3. Completing and deleting
8. Click the checkbox / press Space: strikethrough and muted; counts, progress bar ("3 of 8 done") and status bar update. Click again: reopened.
9. **Delete** (button or Delete key) asks for confirmation with **No** as the default; Yes removes it and selects the neighbour. Right-click menu does the same.

### 4. Organising
10. Make a mix: overdue (yesterday), due today, due tomorrow, undated, several priorities and tags. Check **Today / Upcoming / Overdue / Completed** and their numbers. (A task due today whose time has passed appears in both Today and Overdue: that is intended.)
11. Search (Ctrl+F) matches titles, notes and tags; Esc clears it. Priority and tag filters combine; **Clear filters** appears only when a filter is active; empty results explain themselves.
12. Sort by Manual / Due date / Priority / Newest; completed tasks always sink to the bottom.
13. **Manual order**: *Move up / Move down*, Alt+Up / Alt+Down. With another sort selected you get the hint to switch to Manual order. Works while a filter is active (hidden tasks keep their places).
14. Quit and relaunch: the same view and sort are restored, the window is where you left it, and your manual order is intact.

### 5. Time
15. Create a task due **today at a time 2 minutes from now** and leave the window open: it turns **Overdue** (red, listed under Overdue) by itself without pressing F5.

### 6. Persistence and upgrades
16. Restart the app: all tasks, completion, due dates/times, priorities, tags and order are exactly as left.
17. **Upgrade check**: take the `paperclippy.db` from the previous release (Milestone 2) and launch this build against it: Gem's settings are kept, tasks work, and `backups\pre-migration-v1-to-v2-*.db` exists.
18. Optional failure check: with a *copy* of the data folder, delete the `todos` table using any SQLite tool and open My Tasks: you should see a red message in the status bar (and an entry in the log), **not** a crash.

### 7. Gem
19. Click Gem: the menu starts with **New task..., My tasks, Today's tasks, Overdue tasks** (with counts when non-zero), followed by every old entry. Each one works, including with the task window closed.
20. Add a task: Gem hops and says something encouraging (not every time: at most every 20 s). Complete one: congratulation; complete the **last** open task: confetti, then a remark about the empty list.
21. Turn on **Quiet mode**: Gem still celebrates silently but says nothing about tasks.
22. With overdue tasks present, about 25 seconds after launch Gem gently mentions them once.

### 8. Tray
23. **New Task..., My Tasks, Today's Tasks, Overdue Tasks** all work with the task window closed, open, or minimised, and never create duplicates.

### 9. Keyboard, accessibility, multiple monitors
24. Tab through the window; arrow keys move in the list; Enter / Space / Delete act on the selected task. Narrator reads a row as e.g. "Buy milk, not completed, High priority, due Tomorrow".
25. Drag the window to a second monitor, close, reopen: it returns there. Unplug that monitor: the window comes back onto a visible one. The editor opens centred over the task window.

### Known limitations in 3.2
- No drag-and-drop (use Move up / Move down); no reminders or notifications yet; no Sticky Notes in this codebase.
- "Today" includes tasks already overdue earlier today, so a task can appear in both Today and Overdue.

## Manual checklist — Milestone 1 (Windows)

Use a scratch data folder so your real data is untouched:
`$env:PAPERCLIPPY_DATA_DIR = "$env:TEMP\paperclippy-dev"`.

### Check these first — most likely to need a tweak (never run on Windows yet)
1. **Builds.** `dotnet build` is clean. Report/fix any compile errors in `PaperClippy.App` or `Infrastructure` first.
2. **Gem appears** bottom-right of the primary monitor, full colour, no black/white box around it.
3. **Click-through.** Clicking the empty corners of Gem's window reaches the app underneath; clicking the body drags.
4. **Right-click menu** appears and *Hide Gem* / *Exit PaperClippy* both work.
5. **Drag** feels smooth and Gem stays where dropped.
6. **Tray icon** is visible (check the overflow ^ on Windows 11), crisp at 100% and 150%+ scaling, and its menu works.

### Persistence and recovery
7. Drag Gem, exit via tray, relaunch → same spot.
8. Hide Gem, exit, relaunch → stays hidden; tray *Show Gem* brings it back; relaunching the exe while running also shows it.
9. Launch the exe twice → only one Gem, one tray icon.
10. Exit via tray → tray icon disappears immediately (no ghost); `logs\paperclippy.log` contains start/exit lines.
11. Corrupt it: exit, overwrite `data\paperclippy.db` with random bytes, relaunch → Gem still appears, a
    `paperclippy.db.corrupt-<time>` file sits beside a fresh `paperclippy.db`.

### Multi-monitor and DPI
12. Drag to monitor 2, exit, relaunch → on monitor 2.
13. With Gem on monitor 2, unplug it (or disable in Display settings) → Gem moves to the remaining monitor within ~1 s.
14. Drop Gem almost fully off an edge → it snaps back so it can be grabbed.
15. Mixed DPI (e.g. 100% + 150%): drag across the boundary → Gem keeps its apparent size, no flicker/jump; restart keeps place.
16. Change resolution / taskbar position while running → Gem stays reachable.

### Resource use
17. Leave it idle 30 min: Task Manager shows ~0% CPU and stable memory.
18. *Bring Gem to the Corner* works from the tray, including when Gem is hidden or lost.


## Manual checklist - Milestone 2 (Windows)

None of the WPF code from this milestone has been built or run yet. Do these in order; stop and report at the first
thing that fails (a build error message or a one-line description is plenty).

### 0. It builds
`dotnet build PaperClippy.sln` is clean and `dotnet test` passes (Core: 173 tests; Infrastructure: 14).

### 1. Gem draws correctly
1. Launch with a fresh data folder (`$env:PAPERCLIPPY_DATA_DIR`). Gem appears bottom-right, teal, with eyes and a smile,
   **no box or black background around it**, and a soft shadow.
2. Within ~10 seconds Gem blinks and glances left/right. It should look like `assets/mascot/expressions.png`.
3. Hover over Gem's body and move the mouse around: the pupils follow the pointer. Move away: they recentre.

### 2. First run
4. About a second after launch a bubble appears **beside Gem** with a pointer toward it: *"Hi! I'm Gem..."* and three
   buttons. The text types out and Gem's mouth moves while it does.
5. Try each button on separate runs: *Show me around* (4-step tour: Next / Skip / Done), *Keep it quiet* (Gem confirms,
   Quiet mode is on in the tray menu), *Got it* (bubble closes). Relaunch: the intro must **not** come back.

### 3. The click menu
6. Click Gem (left or right button). A cream bubble with a list opens beside Gem; rows highlight **navy** on hover.
7. Try every row: *Tell me something*, *Show me around*, *Change my look...* (Size / Accessory / Show me an expression, with
   working Back rows and a check mark on the current choice), *Gem settings...*, *Quiet mode*, *Take a nap*, *Hide Gem*,
   *Exit PaperClippy*.
8. Clicking Gem again while the menu is open closes it. Leaving the pointer far away for ~6 s closes it.
9. Click Gem 3 times quickly: an "annoyed" remark. 6 times: a "furious" one.

### 4. Dragging
10. Drag Gem: it widens its eyes, opens its mouth and swings with the drag speed; any bubble closes. Drop it: it
    squashes slightly and the position is remembered after a restart. Dropping it nearly off-screen pulls it back.

### 5. Speech
11. Bubbles stay for the duration set in settings, longer for long text; **hovering pauses the countdown**; the × closes
    it; clicking while it is still typing shows the rest at once.
12. Open the bubble near each screen edge / on a second monitor: it flips to a side that fits and stays on Gem's monitor.
13. Sarcastic lines (set *Attitude: Sassy*) put Gem in the smug face.

### 6. Settings dialog (tray -> Gem Settings...)
14. Every control applies **immediately**: size, accessory, animation (Off = no motion at all), attitude, chattiness,
    bubble time, quiet mode, quiet hours (type `22:00` / `08:00`; garbage text reverts), sleep delay, eyes follow mouse.
15. Quiet mode toggled in the menu, the tray and the dialog stays consistent in all three, and survives a restart.

### 7. Sleeping
16. Set *Fall asleep when I'm away* to 2 minutes, leave the PC alone for about 2 minutes: Gem closes its eyes and Zs
    float up. Move the mouse: it wakes, startles and welcomes you back. *Take a nap* sleeps until you click Gem.

### 8. Focus experiment (the one to test first)
Do this with *Don't take keyboard focus* OFF, then ON (tray menu or settings).
17. Open Notepad and type. Click Gem and use the menu. **OFF:** Notepad loses focus (expected). **ON:** Notepad's title
    bar stays active and you can keep typing right after using Gem.
18. With it ON also check: dragging Gem works, bubble buttons (*Got it*, *Next*) work, menu rows work, the × works, and
    nothing needs a second click.
19. Report which of these, if any, misbehave. If all pass, say so and I will make it the default.

### 9. Cost
20. Task Manager: Gem idle should sit near 0% CPU; brief bumps while blinking/talking are normal; *Celebrating* (menu ->
    Change my look -> Show me an expression -> Celebrating) spikes briefly for ~2.5 s; **Hide Gem** drops to 0%.
    Report it if idle stays above ~1-2%.

### 10. Multi-monitor / DPI (carried over from Milestone 1)
21. Drag Gem across monitors with different scaling: no size jump, bubble appears at the right size beside it.
22. Change the resolution or unplug a monitor while a bubble is open: the bubble closes and Gem stays reachable.

### Known limitations in Milestone 2
- Eyes follow the pointer only while it is over Gem's body (transparent areas are click-through by design).
- No sounds yet, and no Start with Windows (see roadmap).
- Text uses Tahoma, falling back to Segoe UI if Tahoma is missing.

## Known limitations to expect in Milestone 1
- (Superseded by Milestone 2.) Gem now has bubbles and animation; the focus option is described above.
