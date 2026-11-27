using System.Globalization;
using Microsoft.Data.Sqlite;
using PaperClippy.Core.Todos;
using PaperClippy.Infrastructure.Diagnostics;

namespace PaperClippy.Infrastructure.Persistence;

/// <summary>
/// SQLite-backed task storage. Every statement is parameterised. Writes that touch more than one table run in one
/// transaction (taken up front, so concurrent writers wait for each other instead of failing mid-way). Any database
/// problem is logged in full and reported as a <see cref="TodoStorageException"/> with a message fit for the user.
/// </summary>
public sealed class SqliteTodoRepository(SqliteDatabase database, FileLog? log = null) : ITodoRepository
{
    private const string Columns = "id, title, notes, is_completed, priority, due_date, due_time, created_utc, updated_utc, completed_utc, sort_order";

    // ================================================================ reads

    public Task<IReadOnlyList<TodoItem>> GetAllAsync(CancellationToken cancellationToken = default)
        => GuardAsync("read your tasks", async () =>
        {
            await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            var items = await ReadItemsAsync(connection, null, "ORDER BY sort_order, id", [], cancellationToken).ConfigureAwait(false);
            return (IReadOnlyList<TodoItem>)items;
        });

    public Task<TodoItem?> GetAsync(long id, CancellationToken cancellationToken = default)
        => GuardAsync("read that task", async () =>
        {
            await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            return await ReadOneAsync(connection, null, id, cancellationToken).ConfigureAwait(false);
        });

    // ================================================================ writes

    public Task<TodoItem> AddAsync(TodoDraft draft, DateTime nowUtc, CancellationToken cancellationToken = default)
        => GuardAsync("save the new task", async () =>
        {
            await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = connection.BeginTransaction(deferred: false);

            await using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText =
                    """
                    INSERT INTO todos (title, notes, is_completed, priority, due_date, due_time, created_utc, updated_utc, completed_utc, sort_order)
                    VALUES ($title, $notes, 0, $priority, $dueDate, $dueTime, $now, $now, NULL, (SELECT COALESCE(MAX(sort_order), 0) + 1024 FROM todos));
                    """;
                BindDraft(insert, draft);
                insert.Parameters.AddWithValue("$now", ToDb(nowUtc));
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            long id;
            await using (var identity = connection.CreateCommand())
            {
                identity.Transaction = transaction;
                identity.CommandText = "SELECT last_insert_rowid();";
                id = Convert.ToInt64(await identity.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false), CultureInfo.InvariantCulture);
            }

            await InsertTagsAsync(connection, transaction, id, draft.Tags, cancellationToken).ConfigureAwait(false);
            var item = await ReadOneAsync(connection, transaction, id, cancellationToken).ConfigureAwait(false)
                       ?? throw new InvalidOperationException("The task that was just saved could not be read back.");
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return item;
        });

    public Task<TodoItem?> UpdateAsync(long id, TodoDraft draft, DateTime nowUtc, CancellationToken cancellationToken = default)
        => GuardAsync("save your changes", async () =>
        {
            await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = connection.BeginTransaction(deferred: false);

            int changed;
            await using (var update = connection.CreateCommand())
            {
                update.Transaction = transaction;
                update.CommandText =
                    """
                    UPDATE todos
                    SET title = $title, notes = $notes, priority = $priority, due_date = $dueDate, due_time = $dueTime, updated_utc = $now
                    WHERE id = $id;
                    """;
                BindDraft(update, draft);
                update.Parameters.AddWithValue("$now", ToDb(nowUtc));
                update.Parameters.AddWithValue("$id", id);
                changed = await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (changed == 0)
                return null;

            await using (var clear = connection.CreateCommand())
            {
                clear.Transaction = transaction;
                clear.CommandText = "DELETE FROM todo_tags WHERE todo_id = $id;";
                clear.Parameters.AddWithValue("$id", id);
                await clear.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await InsertTagsAsync(connection, transaction, id, draft.Tags, cancellationToken).ConfigureAwait(false);
            var item = await ReadOneAsync(connection, transaction, id, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return item;
        });

    public Task<TodoItem?> SetCompletedAsync(long id, bool completed, DateTime nowUtc, CancellationToken cancellationToken = default)
        => GuardAsync("update that task", async () =>
        {
            await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = connection.BeginTransaction(deferred: false);

            int changed;
            await using (var update = connection.CreateCommand())
            {
                update.Transaction = transaction;
                update.CommandText =
                    "UPDATE todos SET is_completed = $done, completed_utc = $completedAt, updated_utc = $now WHERE id = $id;";
                update.Parameters.AddWithValue("$done", completed ? 1 : 0);
                update.Parameters.AddWithValue("$completedAt", OrDbNull(completed ? ToDb(nowUtc) : null));
                update.Parameters.AddWithValue("$now", ToDb(nowUtc));
                update.Parameters.AddWithValue("$id", id);
                changed = await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            if (changed == 0)
                return null;

            var item = await ReadOneAsync(connection, transaction, id, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return item;
        });

    public Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default)
        => GuardAsync("delete that task", async () =>
        {
            await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();

            // The tags go with it (ON DELETE CASCADE, which needs the foreign_keys pragma every connection sets).
            command.CommandText = "DELETE FROM todos WHERE id = $id;";
            command.Parameters.AddWithValue("$id", id);
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) > 0;
        });

    public Task ReorderAsync(IReadOnlyList<long> orderedIds, CancellationToken cancellationToken = default)
        => GuardAsync<object?>("save the new order", async () =>
        {
            await using var connection = await database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = connection.BeginTransaction(deferred: false);

            var existing = new List<long>();
            await using (var select = connection.CreateCommand())
            {
                select.Transaction = transaction;
                select.CommandText = "SELECT id FROM todos ORDER BY sort_order, id;";
                await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                    existing.Add(reader.GetInt64(0));
            }

            // Listed ids first, in the order given; everything else keeps its current relative order after them.
            var known = existing.ToHashSet();
            var ranked = orderedIds.Where(known.Contains).Distinct().Concat(existing.Except(orderedIds)).ToList();

            for (var i = 0; i < ranked.Count; i++)
            {
                await using var update = connection.CreateCommand();
                update.Transaction = transaction;
                update.CommandText = "UPDATE todos SET sort_order = $order WHERE id = $id;";
                update.Parameters.AddWithValue("$order", (i + 1) * 1024L);
                update.Parameters.AddWithValue("$id", ranked[i]);
                await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return null;
        });

    // ================================================================ helpers

    private static void BindDraft(SqliteCommand command, TodoDraft draft)
    {
        command.Parameters.AddWithValue("$title", draft.Title);
        command.Parameters.AddWithValue("$notes", draft.Notes);
        command.Parameters.AddWithValue("$priority", (int)draft.Priority);
        command.Parameters.AddWithValue("$dueDate", OrDbNull(draft.DueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
        command.Parameters.AddWithValue("$dueTime", OrDbNull(draft.DueTime?.ToString("HH':'mm", CultureInfo.InvariantCulture)));
    }

    private static async Task InsertTagsAsync(SqliteConnection connection, SqliteTransaction transaction, long id, IReadOnlyList<string>? tags, CancellationToken cancellationToken)
    {
        foreach (var tag in tags ?? [])
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO todo_tags (todo_id, tag) VALUES ($id, $tag);";
            command.Parameters.AddWithValue("$id", id);
            command.Parameters.AddWithValue("$tag", tag);
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<TodoItem?> ReadOneAsync(SqliteConnection connection, SqliteTransaction? transaction, long id, CancellationToken cancellationToken)
    {
        var items = await ReadItemsAsync(connection, transaction, "WHERE id = $id", [("$id", id)], cancellationToken).ConfigureAwait(false);
        return items.FirstOrDefault();
    }

    private static async Task<List<TodoItem>> ReadItemsAsync(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        string clause,
        (string Name, object Value)[] parameters,
        CancellationToken cancellationToken)
    {
        var rows = new List<TodoItem>();
        await using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = $"SELECT {Columns} FROM todos {clause};";
            foreach (var (name, value) in parameters)
                select.Parameters.AddWithValue(name, value);

            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rows.Add(new TodoItem(
                    Id: reader.GetInt64(0),
                    Title: reader.GetString(1),
                    Notes: reader.GetString(2),
                    IsCompleted: reader.GetInt64(3) != 0,
                    Priority: (TodoPriority)reader.GetInt32(4),
                    DueDate: reader.IsDBNull(5) ? null : DateOnly.ParseExact(reader.GetString(5), "yyyy-MM-dd", CultureInfo.InvariantCulture),
                    DueTime: reader.IsDBNull(6) ? null : TimeOnly.ParseExact(reader.GetString(6), "HH':'mm", CultureInfo.InvariantCulture),
                    Tags: [],
                    CreatedUtc: FromDb(reader.GetString(7)),
                    UpdatedUtc: FromDb(reader.GetString(8)),
                    CompletedUtc: reader.IsDBNull(9) ? null : FromDb(reader.GetString(9)),
                    SortOrder: reader.GetInt64(10)));
            }
        }

        if (rows.Count == 0)
            return rows;

        var tags = new Dictionary<long, List<string>>();
        await using (var select = connection.CreateCommand())
        {
            select.Transaction = transaction;
            select.CommandText = "SELECT todo_id, tag FROM todo_tags;";
            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var todoId = reader.GetInt64(0);
                if (!tags.TryGetValue(todoId, out var list))
                    tags[todoId] = list = [];

                list.Add(reader.GetString(1));
            }
        }

        return rows
            .Select(r => r with { Tags = tags.TryGetValue(r.Id, out var t) ? t.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList() : [] })
            .ToList();
    }

    /// <summary>
    /// Microsoft.Data.Sqlite rejects a parameter whose value is a C# <c>null</c> ("Value must be set"); SQL NULL has to be
    /// sent as <see cref="DBNull.Value"/>. Every parameter that can be absent goes through here.
    /// </summary>
    private static object OrDbNull(object? value) => value ?? DBNull.Value;

    private static string ToDb(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture);

    private static DateTime FromDb(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    /// <summary>
    /// Runs a database operation off the caller's thread; any failure is logged in full and rethrown as a
    /// <see cref="TodoStorageException"/>. Microsoft.Data.Sqlite's "async" methods actually run synchronously, so without
    /// the hop to the thread pool every query would block the UI thread of a WPF caller.
    /// </summary>
    private async Task<T> GuardAsync<T>(string action, Func<Task<T>> operation)
    {
        try
        {
            return await Task.Run(operation).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or InvalidOperationException or FormatException)
        {
            log?.Error($"Could not {action}.", ex);
            throw new TodoStorageException($"Couldn't {action}. The database reported a problem; details were written to the log.", ex);
        }
    }
}
