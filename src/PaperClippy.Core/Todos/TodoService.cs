namespace PaperClippy.Core.Todos;

public enum TodoChangeKind
{
    Created,
    Updated,
    Completed,
    Reopened,
    Deleted,
    Reordered,
}

/// <summary>Describes a successful change. <see cref="Item"/> is null for deletions and re-ordering.</summary>
public sealed record TodoChange(TodoChangeKind Kind, TodoItem? Item, long Id = 0);

/// <summary>
/// The application's single entry point for tasks: validates input, stamps times, talks to the repository and tells
/// everyone who is listening (the task window, Gem) what changed. It knows nothing about WPF or SQLite.
/// </summary>
public sealed class TodoService(ITodoRepository repository, TimeProvider? timeProvider = null)
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// Raised after every successful change, on whatever thread finished the work (so UI subscribers must marshal to
    /// their own thread). A failing subscriber never breaks the operation; see <see cref="HandlerFailed"/>.
    /// </summary>
    public event Action<TodoChange>? Changed;

    /// <summary>Called if a <see cref="Changed"/> subscriber throws, so the app can log it instead of losing it.</summary>
    public Action<Exception>? HandlerFailed { get; set; }

    public DateTime LocalNow => _time.GetLocalNow().DateTime;

    public Task<IReadOnlyList<TodoItem>> GetAllAsync(CancellationToken cancellationToken = default)
        => repository.GetAllAsync(cancellationToken);

    public async Task<IReadOnlyList<TodoItem>> QueryAsync(TodoQuery query, CancellationToken cancellationToken = default)
    {
        var all = await repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return TodoFilter.Apply(all, query, LocalNow);
    }

    public async Task<TodoSummary> GetSummaryAsync(CancellationToken cancellationToken = default)
    {
        var all = await repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return TodoSchedule.Summarize(all, LocalNow);
    }

    /// <summary>All distinct tags in use, alphabetically.</summary>
    public async Task<IReadOnlyList<string>> GetTagsAsync(CancellationToken cancellationToken = default)
    {
        var all = await repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        return all.SelectMany(t => t.Tags).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<TodoItem> CreateAsync(TodoDraft draft, CancellationToken cancellationToken = default)
    {
        var checkedDraft = Validated(draft);
        var item = await repository.AddAsync(checkedDraft, _time.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false);
        Raise(new TodoChange(TodoChangeKind.Created, item, item.Id));
        return item;
    }

    public async Task<TodoItem> UpdateAsync(long id, TodoDraft draft, CancellationToken cancellationToken = default)
    {
        var checkedDraft = Validated(draft);
        var item = await repository.UpdateAsync(id, checkedDraft, _time.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false)
                   ?? throw new TodoNotFoundException(id);
        Raise(new TodoChange(TodoChangeKind.Updated, item, id));
        return item;
    }

    public async Task<TodoItem> SetCompletedAsync(long id, bool completed, CancellationToken cancellationToken = default)
    {
        var current = await repository.GetAsync(id, cancellationToken).ConfigureAwait(false) ?? throw new TodoNotFoundException(id);
        if (current.IsCompleted == completed)
            return current; // nothing to do, and nothing to announce

        var item = await repository.SetCompletedAsync(id, completed, _time.GetUtcNow().UtcDateTime, cancellationToken).ConfigureAwait(false)
                   ?? throw new TodoNotFoundException(id);
        Raise(new TodoChange(completed ? TodoChangeKind.Completed : TodoChangeKind.Reopened, item, id));
        return item;
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        if (!await repository.DeleteAsync(id, cancellationToken).ConfigureAwait(false))
            throw new TodoNotFoundException(id);

        Raise(new TodoChange(TodoChangeKind.Deleted, null, id));
    }

    public async Task ReorderAsync(IReadOnlyList<long> orderedIds, CancellationToken cancellationToken = default)
    {
        await repository.ReorderAsync(orderedIds, cancellationToken).ConfigureAwait(false);
        Raise(new TodoChange(TodoChangeKind.Reordered, null));
    }

    private static TodoDraft Validated(TodoDraft draft)
    {
        var result = draft.Validate();
        return result.IsValid ? result.Draft : throw new TodoValidationException(result.Errors);
    }

    private void Raise(TodoChange change)
    {
        var handlers = Changed;
        if (handlers is null)
            return;

        foreach (var handler in handlers.GetInvocationList().Cast<Action<TodoChange>>())
        {
            try
            {
                handler(change);
            }
            catch (Exception ex)
            {
                HandlerFailed?.Invoke(ex);
            }
        }
    }
}
