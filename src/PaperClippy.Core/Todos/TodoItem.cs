namespace PaperClippy.Core.Todos;

/// <summary>
/// A saved task. <see cref="DueDate"/> and <see cref="DueTime"/> are local, wall-clock values (a task due "at 17:00"
/// means 17:00 wherever the user is); the timestamps are UTC. <see cref="SortOrder"/> is the user's manual ordering.
/// </summary>
public sealed record TodoItem(
    long Id,
    string Title,
    string Notes,
    bool IsCompleted,
    TodoPriority Priority,
    DateOnly? DueDate,
    TimeOnly? DueTime,
    IReadOnlyList<string> Tags,
    DateTime CreatedUtc,
    DateTime UpdatedUtc,
    DateTime? CompletedUtc,
    long SortOrder);
