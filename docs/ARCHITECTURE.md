# Architecture

## Projects and dependencies

```
PaperClippy.App ──► PaperClippy.Infrastructure ──► PaperClippy.Core
        └────────────────────────────────────────────────▲
```

| Project | Target | Depends on | Holds |
|---|---|---|---|
| `Core` | net10.0 | nothing | Placement geometry, settings, the animation engine, personality, speech, and `GemBrain`. No I/O, no Windows. |
| `Infrastructure` | net10.0 | Core, Microsoft.Data.Sqlite | SQLite database + migrations, settings store, file log, data paths. |
| `App` | net10.0-windows | Core, Infrastructure, CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection | WPF windows, tray icon, Win32 interop, composition root. |

**Why not the nine projects in the brief?** `Mascot`, `Notes`, `Todos`, `Reminders` and `Focus` would be empty shells
today. The rule "avoid unnecessary abstractions" wins; each splits out of Core/App when it has real content
(planned in Milestones 2–4). Anything that can be tested without Windows belongs in Core or Infrastructure.

## Decisions

**Physical pixels and Win32 for window placement.** WPF's `Left/Top` are DIPs and misbehave across monitors with
different scaling. The mascot's position is read/written with `GetWindowRect`/`SetWindowPos` in virtual-screen
pixels, and the process is PerMonitorV2-aware (`app.manifest`). Moving onto a monitor with a different DPI changes
the window's pixel size, so placement re-checks with the real size after the move.

**Reachability is a pure function.** `ScreenPlacement.EnsureVisible` guarantees a window with fewer than 48px visible
(either axis) is pulled onto the nearest monitor. It is called after drags, after display changes (debounced 500 ms
from `SystemEvents.DisplaySettingsChanged`), on show, and at startup. It is fully unit-tested, including negative
coordinates (monitor left of primary), unplugged monitors and oversized windows.

**SQLite.** One file, WAL mode. Schema versions live in `PRAGMA user_version`; each migration runs in its own
transaction together with the version bump, so a failure leaves the database untouched (verified against SQLite).
Rules: never edit a released migration; add a new one. A database newer than the build is refused, not "fixed".
A file SQLite reports as corrupt/not-a-database is *moved aside* with a timestamp, never deleted. A failed
migration is deliberately **not** treated as corruption (that would discard user data because of our own bug).

**Settings are JSON in a key/value table.** Typed repositories (e.g. `MascotPlacementRepository`) sanitize what they
load, so hand-edited or damaged values degrade to defaults instead of crashing.

**Saves never block the UI and stay ordered.** The host chains saves on the thread pool; shutdown waits (≤2 s) for the
last one. State is captured in the window's `Closing` event because the native window no longer exists by `OnExit`.

**Tray via WinForms `NotifyIcon`.** It is native, needs no NuGet package and is a well-trodden path. Cost: referencing
WinForms (plus `Screen` for monitor enumeration). WPF + WinForms define clashing type names, so the App project turns
implicit usings off and WinForms use is confined to two files behind aliases. The icon is drawn at runtime at the exact
size the shell requests (and the HICON is freed to avoid a GDI leak).

**Single instance** via a session-local named mutex plus an auto-reset event so a second launch can wake the first.

**Transparency.** `AllowsTransparency` uses a layered window. Fully transparent pixels are click-through; the body has
an alpha-1/255 hit area so dragging works anywhere on the character. Layered windows are software-rendered — fine for
static art, and a known cost to measure when animation arrives in Milestone 2 (see roadmap).

**Not activating the mascot's window** (`WS_EX_NOACTIVATE`, so clicking Gem never steals focus) was considered and
deliberately deferred: it can interfere with WPF popups/context menus and must be tested on a real machine with speech
bubbles in place.

## Gem's brain (Milestone 2)

The most important decision in Milestone 2: **all of Gem's behaviour lives in `Core`, behind four small interfaces**,
and the WPF layer is deliberately thin.

```
 mouse / timers / presence ──► GemBrain ──► IGemStage ──► MascotHost ──► GemView, BubbleWindow, ...
        (WPF events)        (pure logic)   (interface)     (WPF)         (draw poses, show bubbles)
```

- `GemBrain` decides what happens (react to a click, fall asleep, chatter, open the menu). It talks to the world only
  through `IGemStage` (draw a pose, show/close a bubble, resize, ask the shell to hide/exit/open settings), `IClock`,
  `IScheduler` (one-shot timers) and `IPresenceSource` (time since the user's last input).
- In tests those are a virtual clock/scheduler, so hours of behaviour run in milliseconds and are fully deterministic
  (seeded randomness). In the app they are `SystemClock`, `DispatcherScheduler`, `WindowsPresenceSource` and `MascotHost`.
- `MascotAnimator` turns (state, time, randomness) into a **`Pose`**: plain numbers (eye openness, gaze, mouth, brows,
  squash, tilt, overlay opacities). `GemView` only maps a pose onto transforms. Adding an expression means adding a case
  to one function in Core; the view rarely changes.

**Idle cost.** The animator reports `NextFrameDelay`: a frame interval while something is moving, a long delay (up to
seconds) until the next blink/glance when settled, or "nothing" when fully static. The brain schedules exactly that, so a
settled Gem draws almost nothing, a hidden Gem schedules *nothing*, and the "fall asleep when I'm away" presence check
(every 15 s) only exists if that option is on. Sleeping animates at <= 10 fps and Working at <= 24 fps.
Layered (`AllowsTransparency`) windows are software-rendered, so this pacing is the main CPU defence.

**Personality picks the tone first.** A line's tone (Warm / Witty / Sarcastic) is chosen from the user's attitude
setting, *then* a fresh line within that tone. An early version picked lines directly, and the no-repeat rule quietly
flattened the dial toward whatever mix the library contained (Sassy was only 11 points sassier than Playful); the
tests caught it. Measured now: Gentle 0% sarcastic, Playful ~18%, Sassy ~61%.

**Speech bubbles are their own window**, so they can sit beside Gem without enlarging Gem's click area. The bubble's
size depends on its text, so it is measured first, `BubblePlacement` (pure, tested) chooses a side and position on Gem's
own monitor, then the shape is drawn from `BubbleGeometry` path data. The click menu is the same bubble with choice rows,
which is both the classic assistant look and one component instead of two.

**Non-activating windows** (`WS_EX_NOACTIVATE`, so clicking Gem doesn't steal keyboard focus) are implemented but
**off by default** behind one setting and a tray toggle, because I could not test them: they can interfere with WPF
popups, which is why the menu is a custom bubble rather than a WPF `ContextMenu`. Once confirmed on hardware, flipping the
default is a one-line change in `MascotSettings`.

## Tasks (Milestone 3.2)

```
 TaskWindow / TaskEditorWindow ──► view models ──► TodoService ──► ITodoRepository ──► SqliteTodoRepository ──► SQLite
        (WPF, thin)                (state, commands)  (rules, time, events)   (interface in Core)        (Infrastructure)
```

- **Domain lives in `Core/Todos`** and has no I/O: `TodoDraft` (validation and tag normalisation), `TodoSchedule` (overdue /
  today / upcoming, deadlines, `NextTransition`), `TodoFilter` (views, search, priority/tag filters, four sorts with stable
  tie-breaks and completed-last), `TodoOrdering` (neighbour swap that leaves filtered-out tasks where they are), `TodoText`
  (wording), and `TodoService`, which validates, stamps `TimeProvider` times, calls the repository and raises `Changed`.
- **The database is the source of truth.** The task window reloads from the database after every change (the service's
  `Changed` event, marshalled to the UI thread) instead of patching an in-memory copy; filtering and sorting then happen in
  memory with the same tested code, so there is no second implementation in SQL to keep consistent.
- **Schema (migration 2)**: `todos` (id AUTOINCREMENT so ids are never reused; title, notes, `is_completed`, `priority` 0-3,
  `due_date` as `yyyy-MM-dd`, `due_time` as `HH:mm`, UTC timestamps, `sort_order`) and `todo_tags` (composite key, case-
  insensitive, `ON DELETE CASCADE`). CHECK constraints make the database itself refuse inconsistent rows (blank title,
  priority out of range, completed flag without a completion time, a due time without a due date, malformed dates). Migration 1
  is untouched.
- **Upgrade safety**: before applying pending migrations to an existing database, `SqliteDatabase` takes a consistent copy
  with `VACUUM INTO` into `backups/` (newest 5 kept). A failed upgrade rolls back and leaves the old database intact.
- **Writes** that touch two tables run in one transaction taken **up front** (`BEGIN IMMEDIATE`). A test proved why: with
  deferred transactions, concurrent re-orders (read, then write) fail with "database is locked".
- **Off the UI thread.** `Microsoft.Data.Sqlite`'s async methods are synchronous inside, so the repository wraps every operation
  in `Task.Run`. A test holds a write lock from another connection and checks that a simulated UI thread stays responsive.
- **Errors**: the repository logs the full exception and throws `TodoStorageException` with a user-safe message; the service
  adds `TodoValidationException` and `TodoNotFoundException`; view models turn each into a status-bar message or an inline
  field error, and unexpected exceptions are logged and reported rather than swallowed.
- **Windows are opened by `TaskCoordinator`**: at most one My Tasks window and one editor per task (plus one "new task"
  editor), whether the request came from Gem, the tray or the window itself. Editors are owned by the task window when it is
  open. The window remembers its position (kept on-screen with the same `ScreenPlacement` logic as Gem) and its view/sort.
- **Gem sees tasks only as a `TodoSummary`** (counts) and three events (created, completed, overdue nudge). The host pushes the
  summary at startup, after each change, and at the next moment it could change (`NextTransition`, one timer, no polling).
  Reactions use new personality categories (`TaskCreated`, `TasksOverdue`) plus the existing `TaskCompleted` and `NoTasks`.

**Decision: no drag-and-drop.** Re-ordering uses Move up / Move down (toolbar, context menu, Alt+Up/Down) because a reliable
WPF drag-and-drop could not be built and tested here, and the keyboard route is accessible. It can be added later on top of
`TodoOrdering` without changing storage.

## Known security advisories

**GHSA-2m69-gcr7-jv3q / CVE-2025-6965 (NU1903), suppressed in `Directory.Build.props`.** `Microsoft.Data.Sqlite` bundles
`SQLitePCLRaw.lib.e_sqlite3` 2.1.11, which contains SQLite 3.49.1. SQLite before 3.50.2 can suffer memory corruption when a
*crafted* query uses an aggregate with more terms than the table has columns. Reviewed and accepted for now because:

- no patched version exists on this package line (the advisory lists none, and the latest `Microsoft.Data.Sqlite` still bundles it);
- exploitation needs the attacker to run their own SQL. PaperClippy only executes fixed, parameterised statements it ships with,
  against a local, per-user file, and never runs SQL from a user, a document or the network;
- the suppression names this single advisory, so any other finding still warns.

**To revisit** when `Microsoft.Data.Sqlite` adopts SQLitePCLRaw 3.x (SQLite 3.50.4+), or earlier if PaperClippy ever gains a
feature that runs user-supplied SQL. An untested alternative is to take SQLite from Windows itself (`SQLitePCLRaw.bundle_winsqlite3`),
which trades this advisory for the OS's own servicing and an older SQLite; it was not adopted because it could not be tried here.

## Threading rules

All `MascotHost`/window/tray members run on the UI thread. Anything arriving on another thread (`SystemEvents`, the
single-instance listener) hops via `Dispatcher.InvokeAsync`. Database calls use `ConfigureAwait(false)` throughout the
library layers so synchronous waits on shutdown can never deadlock.

## Dependencies (and why)

`Microsoft.Data.Sqlite` (storage) · `CommunityToolkit.Mvvm` (observable properties/commands) ·
`Microsoft.Extensions.DependencyInjection` (composition root). Test-only: xUnit. Nothing else.

## License note on the reference project

PaperTodo is under PolyForm Noncommercial 1.0.0 with additional terms. PaperClippy neither copies nor derives from its
code or assets; it was used only to understand the expected experience (independent paper windows, capsules, quiet UX).
