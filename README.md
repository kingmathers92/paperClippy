# PaperClippy

A nostalgic, lightweight Windows desktop companion: a little animated paperclip named **Gem** who lives on
your desktop, reacts to you, talks in retro speech bubbles, and (soon) keeps your sticky notes, to-dos, reminders
and focus sessions company.

Native WPF on .NET 10. Fully offline. No account, no telemetry, no cloud. All data stays in a local SQLite file.

> **Status: Milestone 3.2 - the To-Do Manager.** On top of the animated companion from Milestone 2, PaperClippy now has
> a complete task manager: a "My Tasks" window, a fast task editor, due dates and times, priorities, tags, search,
> filters, sorting, manual ordering, and progress - all stored in a local SQLite file - plus Gem and the tray menu
> that open and react to your tasks. **Sticky Notes do not exist yet** (see the note below), and reminders and
> notifications are the next milestone.

![Gem's expressions](assets/mascot/expressions.png)

## Original work

PaperClippy is an independent product. [PaperTodo](https://github.com/snownico0722/PaperTodo) (PolyForm
Noncommercial license) was studied only to understand the desktop-paper experience; no PaperTodo code or
assets are used. Gem is original artwork and is not Microsoft's Office Assistant.

## Heads-up about the brief for this milestone

The Milestone 3.2 brief refers to an "existing Notes implementation" and an "existing Task domain model, repository and
migrations". **This codebase had neither**: it ended at Milestone 2 (Gem, bubbles, personality, settings). So the whole
task stack was built from scratch here (domain, schema, repository, UI, Gem and tray integration), and there was no
Sticky Notes code to preserve or to test for regressions. If you have a separate local copy that already contains
Notes or an earlier task foundation, this work will need merging onto it; the pieces are deliberately separate
(`PaperClippy.Core/Todos`, `SqliteTodoRepository`, `src/PaperClippy.App/Tasks`) to make that practical.

## Build and run (Windows 10/11, x64 or ARM64)

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build PaperClippy.sln
dotnet test  PaperClippy.sln
dotnet run --project src/PaperClippy.App
```

To experiment without touching your real data (this also gives you the first-run intro every time):

```powershell
$env:PAPERCLIPPY_DATA_DIR = "$env:TEMP\paperclippy-dev"
dotnet run --project src/PaperClippy.App
```

Data lives in `%LOCALAPPDATA%\PaperClippy` (`data\paperclippy.db`, `logs\paperclippy.log`).

## The To-Do Manager

- **My Tasks window** (tray -> *My Tasks*, Gem's menu, or Ctrl+N inside it): a sidebar of **All Tasks / Today / Upcoming /
  Overdue / Completed** with live counts, a searchable list, filters by priority and tag, four sort orders (manual,
  due date, priority, newest), a progress bar, helpful empty states, and a status bar that reports every success and failure.
- **Task editor**: only a title is required (type, press Enter). Priority, due date (with Today / Tomorrow / Next week
  buttons), optional due time, notes and tags are optional and tucked under *More details*.
- **Per task**: title, notes, completed, priority (Low / Normal / High / Urgent), due date, optional due time, tags, created /
  updated / completed timestamps, and manual order.
- **Manual ordering** with *Move up / Move down* (toolbar, right-click, or Alt+Up / Alt+Down). Drag-and-drop was deliberately
  **not** built: it cannot be tested here, and the keyboard route is reliable and accessible.
- **Keyboard**: Ctrl+N new, Enter edit, Space complete, Delete delete (with confirmation), Ctrl+F search, F5 refresh, Esc clears search.
- **Gem**: the click menu now starts with *New task...*, *My tasks*, *Today's tasks (n)* and *Overdue tasks (n)* (all the old
  entries are still there). Gem hops and says something encouraging when you add a task, celebrates when you finish one (confetti
  when you clear the list), and mentions overdue tasks gently once after startup and now and then - all through the existing
  personality engine, and all silenced by Quiet mode.
- **Reminders foundation** (no notifications yet): pure functions decide overdue / today / upcoming, and `NextTransition`
  says exactly when the next status change happens, so the next milestone can wake at the right moment instead of polling.
- **Data safety**: tasks live in SQLite (migration 2); every statement is parameterised; saves are transactional; the
  database is **backed up automatically before every schema upgrade** (last 5 kept); database errors become readable messages
  and log entries, never crashes or silent failures; all database work runs off the UI thread.

## What Gem does

**Animation** - nine states (idle, thinking, happy, confused, sleeping, working, celebrating, talking, grabbed) plus a
sarcastic *smug* face. At rest Gem blinks (sometimes twice), glances around and takes a breath; its eyes follow the
pointer while it is over Gem; it squashes when clicked, startles when woken, swings like it's dangling when dragged,
and throws confetti when celebrating. "Animation: Off" keeps the faces but removes all motion.

**Speech bubbles** - retro cream cards with a pointer toward Gem, a hard offset shadow, a stitched inner border,
typewriter text (Gem's mouth flaps while it "types"), a dismiss ×, buttons, and timed dismissal that pauses while you
hover. The bubble picks the side of Gem with room (beside first, then above, then below) and stays on Gem's monitor.

**Personality** - 107 hand-written lines, no AI, no network. Three attitudes: *Gentle* (warm, never sarcastic),
*Playful* (the default: funny, about one line in six dry or sarcastic) and *Sassy* (about 60% sarcastic). Lines never
repeat back-to-back, some are only said at the right time of day, and every sarcastic line comes with a smug face.

**Click menu** - click (or right-click) Gem: *Tell me something*, *Show me around* (a short tour), *Change my look*
(size, accessory, try an expression), *Gem settings*, *Quiet mode*, *Take a nap*, *Hide*, *Exit*.

**Looks** - sizes from 50% to 200%, and accessories (glasses, party hat, bow tie). Colours are defined in one palette
object so other colours can be offered later.

**Courtesy** - Gem only speaks unprompted every so often (never / rarely / sometimes / often), never within three
minutes of its last remark, never over a menu, never in Quiet mode or your quiet hours. It falls asleep when you've been
away (default 5 minutes) and welcomes you back. While hidden it runs nothing at all.

**Settings dialog** (tray -> *Gem Settings...* or the menu): show/hide, size, accessory, animation, attitude, chattiness,
bubble duration, quiet mode, quiet hours, sleep delay, eyes following the mouse, and the focus option below.

**Focus** - clicking Gem normally activates its window like any window. *"Don't take keyboard focus" (experimental,
off by default)* uses a non-activating window so the app you were typing in stays active. It needs testing on real
hardware before it becomes the default - see [docs/TESTING.md](docs/TESTING.md).

Everything from Milestone 1 still applies: draggable, remembers where it lives, never lost off-screen, tray icon,
single instance, SQLite with migrations and damaged-file recovery.

## What the first real Windows build found (and what was fixed)

The first `dotnet build` / `dotnet test` on a real Windows machine (run by the project owner) is the check that mattered. It found:

| Finding | Cause | Status |
|---|---|---|
| `PaperClippy.App` failed to build: `RetroTokens.xaml: MC3074 'Setter.Template' does not exist` | My mistake from Milestone 2: a `Setter` holds its content in `<Setter.Value>`. Valid XML, so no earlier check could see it. | **Fixed**, and a new test lists every `Type.Property` element the XAML uses so an unknown one fails the test run |
| 18 of 39 Infrastructure tests failed: `InvalidOperationException: Value must be set` | The real `Microsoft.Data.Sqlite` rejects a C# `null` parameter (SQL NULL must be `DBNull.Value`). My stand-in for the provider accepted it, hiding a real bug that would have made *saving any task without a due date fail*. | **Fixed** (3 parameters), and the stand-in is now strict in the same way |
| `NU1903` warning on `SQLitePCLRaw.lib.e_sqlite3 2.1.11` (CVE-2025-6965) | The SQLite build bundled with `Microsoft.Data.Sqlite` is 3.49.1; no patched package exists on this package line | **Suppressed for that one advisory, with a written rationale** (see ARCHITECTURE.md). Not fixed: revisit when the provider moves to a SQLite >= 3.50.2 |
| Core: **252 of 252 tests passed** on real xUnit | | confirmed |

`PaperClippy.App`'s C# has still **not been compiled** (the XAML error stops the build first), so more compile errors are likely.

## Verification status - please read

This was written in a Linux sandbox with no access to NuGet or Windows, so **the WPF layer has never been compiled or run**.
Nothing below is claimed beyond what was actually executed.

| Part | Implemented | Verified how |
|---|---|---|
| Task domain: validation, tags, due-date / overdue / today / upcoming rules, filtering, sorting, manual ordering, wording | yes | **Tested: 59 unit tests executed and passing** (Core total: **253**) |
| `TodoService` (create / update / complete / delete / reorder, timestamps, local-time handling, events, failures) | yes | **Tested** against an in-memory repository, executed |
| SQLite storage: schema, round-trips, restart persistence, cascade delete, constraints, concurrency, backups, migration from the previous release, failure handling | yes | **Tested: 39 Infrastructure tests (25 of them new for tasks) executed against real SQLite 3.45** through a strict P/Invoke stand-in for `Microsoft.Data.Sqlite` (not the real NuGet package); mutation-checked |
| Gem's brain: menu entries, host commands, task reactions, overdue reminders | yes | **Tested**: 16 tests on a virtual clock, executed |
| XAML/project sanity (well-formed, unique names, handlers exist, resource keys exist) | yes | **Tested**: executed over every real XAML file; proven to catch the original `GemView.xaml` bug |
| WPF windows and view models (`TaskWindow`, `TaskEditorWindow`, view models, `TaskCoordinator`, tray and Gem wiring) | yes | **Not tested.** Syntax-checked by the compiler (no syntax errors), XAML cross-checked, desk-reviewed. Never built or run. |
| Drag-and-drop reordering | **no** (Move up/down instead) | n/a |
| Reminders / notifications | **no** (foundation only) | n/a |
| Sticky Notes | **not in this codebase** | n/a |

The commands in the brief (`dotnet restore/build/test PaperClippy.sln`) **could not be run here** (no NuGet, no Windows).
What was run instead is listed in [docs/TESTING.md](docs/TESTING.md). The first real `dotnet build` on Windows is the true
test of `PaperClippy.App`; expect, at worst, small compile fixes.

## Layout

```
src/PaperClippy.Core            pure logic, zero dependencies: tasks, animation, personality, speech, brain (runs/tests anywhere)
src/PaperClippy.Infrastructure  SQLite: migrations, backups, settings and task storage, file log (Microsoft.Data.Sqlite)
src/PaperClippy.App             WPF shell: Gem, bubble, settings dialog, task manager and editor, tray, Win32 interop
tests/                          xUnit tests for Core and Infrastructure
assets/                         Gem artwork (SVG sources, expression sheet), icons
docs/                           architecture, roadmap, mascot identity, manual test plan
```

More: [Architecture](docs/ARCHITECTURE.md) · [Roadmap](docs/ROADMAP.md) · [Gem's identity](docs/MASCOT.md) · [Testing](docs/TESTING.md)
