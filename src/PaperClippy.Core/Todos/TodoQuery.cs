using System.Text.Json.Serialization;

namespace PaperClippy.Core.Todos;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TodoView
{
    All,
    Today,
    Upcoming,
    Overdue,
    Completed,
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TodoSort
{
    /// <summary>The user's own order (what Move up / Move down changes).</summary>
    Manual,
    DueDate,
    Priority,
    Created,
}

/// <summary>What the task list should show.</summary>
public sealed record TodoQuery(
    TodoView View = TodoView.All,
    string? Search = null,
    TodoPriority? Priority = null,
    string? Tag = null,
    TodoSort Sort = TodoSort.Manual);

/// <summary>Filters and sorts tasks in memory. The database is the source of truth; this decides what is shown.</summary>
public static class TodoFilter
{
    public static IReadOnlyList<TodoItem> Apply(IEnumerable<TodoItem> items, TodoQuery query, DateTime now)
    {
        var words = (query.Search ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        var matching = items.Where(item =>
            MatchesView(item, query.View, now)
            && (query.Priority is null || item.Priority == query.Priority)
            && (string.IsNullOrWhiteSpace(query.Tag) || item.Tags.Contains(query.Tag, StringComparer.OrdinalIgnoreCase))
            && words.All(word => Contains(item, word)));

        return Sort(matching, query.Sort);
    }

    public static bool MatchesView(TodoItem item, TodoView view, DateTime now) => view switch
    {
        TodoView.Today => TodoSchedule.IsDueToday(item, now),
        TodoView.Upcoming => TodoSchedule.IsUpcoming(item, now),
        TodoView.Overdue => TodoSchedule.IsOverdue(item, now),
        TodoView.Completed => item.IsCompleted,
        _ => true,
    };

    /// <summary>
    /// Open tasks always come before completed ones; within each group the chosen sort applies, with stable tie-breaks
    /// (so the list never shuffles between refreshes).
    /// </summary>
    public static IReadOnlyList<TodoItem> Sort(IEnumerable<TodoItem> items, TodoSort sort)
    {
        var ordered = items.OrderBy(i => i.IsCompleted);

        IOrderedEnumerable<TodoItem> result = sort switch
        {
            TodoSort.DueDate => ordered
                .ThenBy(i => TodoSchedule.Deadline(i) ?? DateTime.MaxValue)
                .ThenByDescending(i => i.Priority)
                .ThenBy(i => i.SortOrder),
            TodoSort.Priority => ordered
                .ThenByDescending(i => i.Priority)
                .ThenBy(i => TodoSchedule.Deadline(i) ?? DateTime.MaxValue)
                .ThenBy(i => i.SortOrder),
            TodoSort.Created => ordered
                .ThenByDescending(i => i.CreatedUtc),
            _ => ordered
                .ThenBy(i => i.SortOrder),
        };

        return result.ThenBy(i => sort == TodoSort.Created ? -i.Id : i.Id).ToList();
    }

    private static bool Contains(TodoItem item, string word)
        => item.Title.Contains(word, StringComparison.OrdinalIgnoreCase)
           || item.Notes.Contains(word, StringComparison.OrdinalIgnoreCase)
           || item.Tags.Any(t => t.Contains(word, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Manual re-ordering.</summary>
public static class TodoOrdering
{
    /// <summary>
    /// Moves <paramref name="id"/> one place up (-1) or down (+1) in what the user currently sees, by swapping places with
    /// its visible neighbour. Hidden (filtered-out) tasks keep their positions. Returns the new full manual order, or null
    /// when the move is impossible (already at the end, or the neighbour is in the other group of open/completed tasks).
    /// </summary>
    public static IReadOnlyList<long>? SwapWithNeighbour(IReadOnlyList<TodoItem> allTasks, IReadOnlyList<TodoItem> visible, long id, int direction)
    {
        var index = -1;
        for (var i = 0; i < visible.Count; i++)
        {
            if (visible[i].Id == id)
            {
                index = i;
                break;
            }
        }

        var neighbourIndex = index + direction;
        if (index < 0 || neighbourIndex < 0 || neighbourIndex >= visible.Count || direction == 0)
            return null;

        var item = visible[index];
        var neighbour = visible[neighbourIndex];
        if (item.IsCompleted != neighbour.IsCompleted)
            return null;

        var order = allTasks.OrderBy(t => t.SortOrder).ThenBy(t => t.Id).Select(t => t.Id).ToList();
        var a = order.IndexOf(item.Id);
        var b = order.IndexOf(neighbour.Id);
        if (a < 0 || b < 0)
            return null;

        (order[a], order[b]) = (order[b], order[a]);
        return order;
    }
}
