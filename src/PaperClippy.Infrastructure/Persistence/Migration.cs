namespace PaperClippy.Infrastructure.Persistence;

/// <summary>One forward-only schema step. <see cref="Version"/> is stored in <c>PRAGMA user_version</c>.</summary>
public sealed record Migration(int Version, string Description, string Sql);

/// <summary>
/// The schema history. Rules: never edit a released migration; add a new one. Each migration runs
/// in its own transaction together with the version bump, so a failure leaves the database untouched.
/// </summary>
public static class Migrations
{
    public static IReadOnlyList<Migration> All { get; } =
    [
        new(1, "Settings key/value store",
            """
            CREATE TABLE settings (
                key         TEXT NOT NULL PRIMARY KEY,
                value       TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            ) WITHOUT ROWID;
            """),

        new(2, "To-do tasks and their tags",
            """
            CREATE TABLE todos (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                title         TEXT    NOT NULL CHECK (length(trim(title)) > 0),
                notes         TEXT    NOT NULL DEFAULT '',
                is_completed  INTEGER NOT NULL DEFAULT 0 CHECK (is_completed IN (0, 1)),
                priority      INTEGER NOT NULL DEFAULT 1 CHECK (priority BETWEEN 0 AND 3),
                due_date      TEXT    NULL CHECK (due_date IS NULL OR due_date GLOB '[0-9][0-9][0-9][0-9]-[0-9][0-9]-[0-9][0-9]'),
                due_time      TEXT    NULL CHECK (due_time IS NULL OR (due_date IS NOT NULL AND due_time GLOB '[0-2][0-9]:[0-5][0-9]')),
                created_utc   TEXT    NOT NULL,
                updated_utc   TEXT    NOT NULL,
                completed_utc TEXT    NULL,
                sort_order    INTEGER NOT NULL,
                CHECK ((is_completed = 1) = (completed_utc IS NOT NULL))
            );
            CREATE INDEX ix_todos_open_due ON todos (is_completed, due_date);
            CREATE INDEX ix_todos_sort ON todos (sort_order);

            CREATE TABLE todo_tags (
                todo_id INTEGER NOT NULL REFERENCES todos (id) ON DELETE CASCADE,
                tag     TEXT    NOT NULL COLLATE NOCASE,
                PRIMARY KEY (todo_id, tag)
            ) WITHOUT ROWID;
            CREATE INDEX ix_todo_tags_tag ON todo_tags (tag);
            """),
    ];
}
