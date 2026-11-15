using PaperClippy.Core.Todos;

namespace PaperClippy.Core.Tests.Support;

/// <summary>A clock that only moves when told, with a configurable local time zone.</summary>
public sealed class ManualTimeProvider(DateTimeOffset utcNow, TimeZoneInfo? zone = null) : TimeProvider
{
    private DateTimeOffset _utcNow = utcNow;
    private readonly TimeZoneInfo _zone = zone ?? TimeZoneInfo.Utc;

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public override TimeZoneInfo LocalTimeZone => _zone;

    public void Advance(TimeSpan span) => _utcNow += span;
}

/// <summary>
/// A repository with the same observable behaviour as the SQLite one (auto ids, manual order appended at the end,
/// completion timestamps) plus the ability to fail on demand.
/// </summary>
public sealed class InMemoryTodoRepository : ITodoRepository
{
    private readonly List<TodoItem> _items = [];
    private readonly object _gate = new();
    private long _nextId = 1;

    public Exception? FailWith { get; set; }

    public IReadOnlyList<TodoItem> Items { get { lock (_gate) return _items.ToList(); } }

    private static IReadOnlyList<string> SortedTags(IReadOnlyList<string>? tags) => (tags ?? []).OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToList();

    private void MaybeFail()
    {
        if (FailWith is not null)
            throw FailWith;
    }

    public Task<IReadOnlyList<TodoItem>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        MaybeFail();
        lock (_gate)
            return Task.FromResult<IReadOnlyList<TodoItem>>(_items.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToList());
    }

    public Task<TodoItem?> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        MaybeFail();
        lock (_gate)
            return Task.FromResult(_items.FirstOrDefault(i => i.Id == id));
    }

    public Task<TodoItem> AddAsync(TodoDraft draft, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        MaybeFail();
        lock (_gate)
        {
            var item = new TodoItem(_nextId++, draft.Title, draft.Notes, false, draft.Priority, draft.DueDate, draft.DueTime,
                SortedTags(draft.Tags), nowUtc, nowUtc, null, (_items.Count == 0 ? 0 : _items.Max(i => i.SortOrder)) + 1024);
            _items.Add(item);
            return Task.FromResult(item);
        }
    }

    public Task<TodoItem?> UpdateAsync(long id, TodoDraft draft, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        MaybeFail();
        lock (_gate)
        {
            var index = _items.FindIndex(i => i.Id == id);
            if (index < 0)
                return Task.FromResult<TodoItem?>(null);

            _items[index] = _items[index] with
            {
                Title = draft.Title, Notes = draft.Notes, Priority = draft.Priority, DueDate = draft.DueDate,
                DueTime = draft.DueTime, Tags = SortedTags(draft.Tags), UpdatedUtc = nowUtc,
            };
            return Task.FromResult<TodoItem?>(_items[index]);
        }
    }

    public Task<TodoItem?> SetCompletedAsync(long id, bool completed, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        MaybeFail();
        lock (_gate)
        {
            var index = _items.FindIndex(i => i.Id == id);
            if (index < 0)
                return Task.FromResult<TodoItem?>(null);

            _items[index] = _items[index] with { IsCompleted = completed, CompletedUtc = completed ? nowUtc : null, UpdatedUtc = nowUtc };
            return Task.FromResult<TodoItem?>(_items[index]);
        }
    }

    public Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        MaybeFail();
        lock (_gate)
            return Task.FromResult(_items.RemoveAll(i => i.Id == id) > 0);
    }

    public Task ReorderAsync(IReadOnlyList<long> orderedIds, CancellationToken cancellationToken = default)
    {
        MaybeFail();
        lock (_gate)
        {
            var ranked = orderedIds.Concat(_items.OrderBy(i => i.SortOrder).Select(i => i.Id).Except(orderedIds)).ToList();
            for (var i = 0; i < _items.Count; i++)
            {
                var rank = ranked.IndexOf(_items[i].Id);
                _items[i] = _items[i] with { SortOrder = (rank + 1) * 1024L };
            }
        }

        return Task.CompletedTask;
    }
}

public static class Todos
{
    /// <summary>"Now" for all schedule tests: Tuesday 10 November 2026, 14:00 local.</summary>
    public static readonly DateTime Now = new(2026, 11, 10, 14, 0, 0);

    public static DateOnly Day(int offset) => DateOnly.FromDateTime(Now).AddDays(offset);

    public static TodoItem Make(
        long id,
        string title = "Task",
        int? dueInDays = null,
        string? time = null,
        bool done = false,
        TodoPriority priority = TodoPriority.Normal,
        string[]? tags = null,
        string notes = "",
        long? order = null,
        int createdMinutesAgo = 0)
        => new(id, title, notes, done, priority,
            dueInDays is { } d ? Day(d) : null,
            time is null ? null : TimeOnly.Parse(time, System.Globalization.CultureInfo.InvariantCulture),
            tags ?? [],
            Now.ToUniversalTime().AddMinutes(-createdMinutesAgo),
            Now.ToUniversalTime(),
            done ? Now.ToUniversalTime() : null,
            order ?? id * 1024);
}
