using System;
using System.Linq;
using PaperClippy.Core.Todos;

namespace PaperClippy.App.Tasks;

/// <summary>One task as the list shows it. Immutable: the list is rebuilt from the database after every change.</summary>
public sealed class TodoRowViewModel
{
    public TodoRowViewModel(TodoItem item, DateTime now)
    {
        Item = item;
        Status = TodoSchedule.GetStatus(item, now);
        DueText = TodoText.DueLabel(item, now);
        NotesPreview = TodoText.NotesPreview(item.Notes);
        TagsText = string.Join("  ", item.Tags.Select(t => "#" + t));
        PriorityText = item.Priority == TodoPriority.Normal ? string.Empty : item.Priority.ToString();

        var parts = new[]
        {
            item.Title,
            item.IsCompleted ? "completed" : "not completed",
            item.Priority + " priority",
            DueText.Length > 0 ? (Status == DueStatus.Overdue ? "overdue, due " : "due ") + DueText : string.Empty,
            TagsText,
        };
        AutomationName = string.Join(", ", parts.Where(p => p.Length > 0));
    }

    public TodoItem Item { get; }

    public long Id => Item.Id;

    public string Title => Item.Title;

    public bool IsCompleted => Item.IsCompleted;

    public TodoPriority Priority => Item.Priority;

    public DueStatus Status { get; }

    public string DueText { get; }

    public bool HasDue => DueText.Length > 0;

    public string NotesPreview { get; }

    public bool HasNotes => NotesPreview.Length > 0;

    public string TagsText { get; }

    public bool HasTags => TagsText.Length > 0;

    public string PriorityText { get; }

    public bool ShowPriority => PriorityText.Length > 0;

    /// <summary>What a screen reader announces for the row.</summary>
    public string AutomationName { get; }
}
