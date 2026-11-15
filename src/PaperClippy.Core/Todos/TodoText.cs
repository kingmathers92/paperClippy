using System.Globalization;

namespace PaperClippy.Core.Todos;

/// <summary>Plain-language wording for tasks, kept out of the UI so it can be tested.</summary>
public static class TodoText
{
    /// <summary>"Today 17:00", "Tomorrow", "Friday", "3 Feb 2027": how a due date reads at a glance. Empty when there is no due date.</summary>
    public static string DueLabel(TodoItem item, DateTime now, CultureInfo? culture = null)
    {
        if (item.DueDate is not { } date)
            return string.Empty;

        culture ??= CultureInfo.CurrentCulture;
        var days = date.DayNumber - DateOnly.FromDateTime(now).DayNumber;
        var day = days switch
        {
            0 => "Today",
            1 => "Tomorrow",
            -1 => "Yesterday",
            > 1 and < 7 => date.ToString("dddd", culture),
            _ => date.ToString("d MMM yyyy", culture),
        };

        return item.DueTime is { } time ? $"{day} {time.ToString("HH':'mm", CultureInfo.InvariantCulture)}" : day;
    }

    /// <summary>The first line of the notes, shortened with an ellipsis, for the list.</summary>
    public static string NotesPreview(string? notes, int maxLength = 90)
    {
        var first = (notes ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
        return first.Length <= maxLength ? first : first[..(maxLength - 1)].TrimEnd() + "…";
    }

    /// <summary>What to show instead of an empty list.</summary>
    public static string EmptyMessage(TodoView view, bool filtered, int totalTasks)
    {
        if (filtered)
            return "No tasks match your search or filters.";

        return view switch
        {
            TodoView.Today => "Nothing is due today.",
            TodoView.Upcoming => "Nothing coming up.",
            TodoView.Overdue => "Nothing is overdue. Nicely done!",
            TodoView.Completed => "No completed tasks yet.",
            _ => totalTasks == 0
                ? "No tasks yet. Click New task (or press Ctrl+N) to add your first one."
                : "Nothing to show.",
        };
    }

    /// <summary>"3 of 8 done", or an empty-list wording.</summary>
    public static string ProgressLabel(TodoSummary summary)
    {
        var total = summary.Open + summary.Completed;
        return total == 0 ? "No tasks" : $"{summary.Completed} of {total} done";
    }

    /// <summary>Completed share of all tasks, 0 to 100.</summary>
    public static double ProgressPercent(TodoSummary summary)
    {
        var total = summary.Open + summary.Completed;
        return total == 0 ? 0 : 100.0 * summary.Completed / total;
    }
}
