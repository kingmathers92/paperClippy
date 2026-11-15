namespace PaperClippy.Core.Todos;

/// <summary>Storage for tasks. Implementations must be safe to call from any thread and throw <see cref="TodoStorageException"/> on failure.</summary>
public interface ITodoRepository
{
    Task<IReadOnlyList<TodoItem>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<TodoItem?> GetAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Adds a task at the end of the manual order. <paramref name="draft"/> has already been validated and normalised.</summary>
    Task<TodoItem> AddAsync(TodoDraft draft, DateTime nowUtc, CancellationToken cancellationToken = default);

    /// <summary>Replaces the task's editable fields. Returns null if no such task exists.</summary>
    Task<TodoItem?> UpdateAsync(long id, TodoDraft draft, DateTime nowUtc, CancellationToken cancellationToken = default);

    /// <summary>Marks a task done or open again (stamping or clearing its completion time). Returns null if no such task exists.</summary>
    Task<TodoItem?> SetCompletedAsync(long id, bool completed, DateTime nowUtc, CancellationToken cancellationToken = default);

    /// <summary>Deletes a task and its tags. Returns false if no such task existed.</summary>
    Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default);

    /// <summary>Makes the manual order match <paramref name="orderedIds"/> (ids not listed keep their relative order after them).</summary>
    Task ReorderAsync(IReadOnlyList<long> orderedIds, CancellationToken cancellationToken = default);
}

/// <summary>The task store could not be read or written. The message is safe to show to the user.</summary>
public sealed class TodoStorageException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The task no longer exists (for example it was deleted in another window).</summary>
public sealed class TodoNotFoundException(long id) : Exception("That task no longer exists.")
{
    public long Id { get; } = id;
}

public sealed class TodoValidationException(IReadOnlyList<TodoValidationError> errors)
    : Exception(string.Join(" ", errors.Select(e => e.Message)))
{
    public IReadOnlyList<TodoValidationError> Errors { get; } = errors;
}
