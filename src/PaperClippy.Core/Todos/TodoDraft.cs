using System.Text.RegularExpressions;

namespace PaperClippy.Core.Todos;

public sealed record TodoValidationError(string Field, string Message);

public sealed class TodoValidationResult(TodoDraft draft, IReadOnlyList<TodoValidationError> errors)
{
    /// <summary>The draft with whitespace tidied and tags normalised (valid or not).</summary>
    public TodoDraft Draft { get; } = draft;

    public IReadOnlyList<TodoValidationError> Errors { get; } = errors;

    public bool IsValid => Errors.Count == 0;

    public string? ErrorFor(string field) => Errors.FirstOrDefault(e => e.Field == field)?.Message;
}

/// <summary>What the user typed into the editor: everything needed to create or update a task.</summary>
public sealed record TodoDraft(
    string Title,
    string Notes = "",
    TodoPriority Priority = TodoPriority.Normal,
    DateOnly? DueDate = null,
    TimeOnly? DueTime = null,
    IReadOnlyList<string>? Tags = null)
{
    public const int MaxTitleLength = 200;
    public const int MaxNotesLength = 4000;
    public const int MaxTagLength = 30;
    public const int MaxTags = 10;

    public static TodoDraft FromItem(TodoItem item) => new(item.Title, item.Notes, item.Priority, item.DueDate, item.DueTime, item.Tags);

    /// <summary>
    /// Tidies the input (collapses whitespace, normalises tags) and checks it. Problems are reported rather than silently
    /// "fixed" by cutting text off.
    /// </summary>
    public TodoValidationResult Validate()
    {
        var errors = new List<TodoValidationError>();

        var title = Regex.Replace(Title ?? string.Empty, @"\s+", " ").Trim();
        if (title.Length == 0)
            errors.Add(new("Title", "Give the task a title."));
        else if (title.Length > MaxTitleLength)
            errors.Add(new("Title", $"The title is too long ({title.Length} of {MaxTitleLength} characters)."));

        var notes = (Notes ?? string.Empty).Replace("\r\n", "\n").Trim();
        if (notes.Length > MaxNotesLength)
            errors.Add(new("Notes", $"The notes are too long ({notes.Length} of {MaxNotesLength} characters)."));

        if (!Enum.IsDefined(Priority))
            errors.Add(new("Priority", "Choose a priority."));

        if (DueTime is not null && DueDate is null)
            errors.Add(new("DueTime", "A due time needs a due date."));

        var tags = TagParser.Normalize(Tags ?? []);
        if (tags.Count > MaxTags)
            errors.Add(new("Tags", $"Use at most {MaxTags} tags."));

        var tooLong = tags.FirstOrDefault(t => t.Length > MaxTagLength);
        if (tooLong is not null)
            errors.Add(new("Tags", $"The tag '{Shorten(tooLong)}' is longer than {MaxTagLength} characters."));

        var dueTime = DueTime is { } t && DueDate is not null ? new TimeOnly(t.Hour, t.Minute) : (TimeOnly?)null; // whole minutes: that is all the editor and the database keep
        var normalized = new TodoDraft(title, notes, Priority, DueDate, dueTime, tags);
        return new TodoValidationResult(normalized, errors);
    }

    private static string Shorten(string text) => text.Length <= 12 ? text : text[..12] + "…";
}

/// <summary>Turns what a person types ("work, #home;  Errands") into clean, distinct tags.</summary>
public static class TagParser
{
    /// <summary>Splits free text on commas, semicolons and line breaks.</summary>
    public static IReadOnlyList<string> Split(string? text)
        => string.IsNullOrWhiteSpace(text) ? [] : Normalize(text.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Trims, strips a leading #, collapses spaces, drops blanks and case-insensitive duplicates (first spelling wins).</summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string> tags)
    {
        var result = new List<string>();
        foreach (var raw in tags)
        {
            var tag = Regex.Replace(raw ?? string.Empty, @"\s+", " ").Trim().TrimStart('#').Trim();
            if (tag.Length > 0 && !result.Contains(tag, StringComparer.OrdinalIgnoreCase))
                result.Add(tag);
        }

        return result;
    }

    public static string Join(IEnumerable<string> tags) => string.Join(", ", tags);
}
