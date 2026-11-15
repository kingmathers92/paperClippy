namespace PaperClippy.Core.Todos;

public enum DueStatus
{
    /// <summary>No due date.</summary>
    None,
    Completed,
    Overdue,
    DueToday,
    Upcoming,
}

/// <summary>Counts for the badge numbers, Gem's menu and its remarks.</summary>
public sealed record TodoSummary(int Open, int Overdue, int DueToday, int Upcoming, int Completed)
{
    public static TodoSummary Empty { get; } = new(0, 0, 0, 0, 0);
}

/// <summary>
/// Everything that depends on "what time is it relative to a task": overdue, today, upcoming. Pure functions of the task
/// and a local date/time, so a future reminder engine can reuse them without touching any UI.
/// </summary>
/// <remarks>
/// Rules: a task with only a date is overdue once that day is over (from midnight). A task with a date and a time is
/// overdue once that time has passed. Completed tasks are never overdue, today or upcoming. "Today" includes tasks that
/// are already overdue earlier today, so a task can appear in both Today and Overdue.
/// </remarks>
public static class TodoSchedule
{
    /// <summary>The moment the task stops being on time: its due time, or the end of its due day when it has no time.</summary>
    public static DateTime? Deadline(TodoItem item)
    {
        if (item.DueDate is not { } date)
            return null;

        return item.DueTime is { } time
            ? date.ToDateTime(time)
            : date.AddDays(1).ToDateTime(TimeOnly.MinValue);
    }

    public static bool IsOverdue(TodoItem item, DateTime now)
    {
        if (item.IsCompleted || Deadline(item) is not { } deadline)
            return false;

        return item.DueTime is null ? now >= deadline : now > deadline;
    }

    public static bool IsDueToday(TodoItem item, DateTime now)
        => !item.IsCompleted && item.DueDate == DateOnly.FromDateTime(now);

    public static bool IsUpcoming(TodoItem item, DateTime now)
        => !item.IsCompleted && item.DueDate is { } date && date > DateOnly.FromDateTime(now);

    public static DueStatus GetStatus(TodoItem item, DateTime now)
    {
        if (item.IsCompleted)
            return DueStatus.Completed;

        if (item.DueDate is null)
            return DueStatus.None;

        if (IsOverdue(item, now))
            return DueStatus.Overdue;

        return IsDueToday(item, now) ? DueStatus.DueToday : DueStatus.Upcoming;
    }

    /// <summary>Time left until the deadline (negative once passed), or null if the task has no due date.</summary>
    public static TimeSpan? TimeUntilDeadline(TodoItem item, DateTime now) => Deadline(item) - now;

    public static TodoSummary Summarize(IEnumerable<TodoItem> items, DateTime now)
    {
        int open = 0, overdue = 0, today = 0, upcoming = 0, completed = 0;
        foreach (var item in items)
        {
            if (item.IsCompleted)
            {
                completed++;
                continue;
            }

            open++;
            if (IsOverdue(item, now)) overdue++;
            if (IsDueToday(item, now)) today++;
            if (IsUpcoming(item, now)) upcoming++;
        }

        return new TodoSummary(open, overdue, today, upcoming, completed);
    }

    /// <summary>
    /// The next moment at which any task's status could change (midnight, or a timed task passing its deadline).
    /// A UI or reminder engine can sleep until exactly then instead of polling.
    /// </summary>
    public static DateTime NextTransition(IEnumerable<TodoItem> items, DateTime now)
    {
        var next = now.Date.AddDays(1);
        foreach (var item in items)
        {
            if (item.IsCompleted || item.DueTime is null || Deadline(item) is not { } deadline)
                continue;

            var becomesOverdue = deadline.AddSeconds(1);
            if (becomesOverdue > now && becomesOverdue < next)
                next = becomesOverdue;
        }

        return next;
    }
}
