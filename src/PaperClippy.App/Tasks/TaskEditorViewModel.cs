using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PaperClippy.Core.Todos;
using PaperClippy.Infrastructure.Diagnostics;

namespace PaperClippy.App.Tasks;

public sealed record EditorPriority(string Label, TodoPriority Value);

/// <summary>
/// The create/edit form. Only a title is required; everything else is optional. Input is checked by the tested Core
/// validation, and every problem is shown next to the field it belongs to. The form stays open (with the user's text intact)
/// whenever saving fails.
/// </summary>
public sealed partial class TaskEditorViewModel : ObservableObject
{
    private readonly TodoService _todos;
    private readonly TodoItem? _existing;
    private readonly IReadOnlyList<string> _knownTags;
    private readonly Action<bool> _close;
    private readonly FileLog _log;

    public TaskEditorViewModel(TodoService todos, TodoItem? existing, IReadOnlyList<string> knownTags, Action<bool> close, FileLog log)
    {
        _todos = todos;
        _existing = existing;
        _knownTags = knownTags;
        _close = close;
        _log = log;

        PriorityOptions =
        [
            new EditorPriority("Low", TodoPriority.Low),
            new EditorPriority("Normal", TodoPriority.Normal),
            new EditorPriority("High", TodoPriority.High),
            new EditorPriority("Urgent", TodoPriority.Urgent),
        ];

        SelectedPriority = PriorityOptions.First(p => p.Value == (existing?.Priority ?? TodoPriority.Normal));

        if (existing is not null)
        {
            Title = existing.Title;
            Notes = existing.Notes;
            DueDate = existing.DueDate?.ToDateTime(TimeOnly.MinValue);
            DueTime = existing.DueTime?.ToString("HH':'mm", CultureInfo.InvariantCulture) ?? string.Empty;
            TagsText = TagParser.Join(existing.Tags);
            DetailsExpanded = existing.Notes.Length > 0 || existing.DueTime is not null || existing.Tags.Count > 0;
        }

        RefreshSuggestions();
    }

    public bool IsNew => _existing is null;

    public string WindowTitle => IsNew ? "New task" : "Edit task";

    public string SaveLabel => IsNew ? "Add task" : "Save changes";

    public IReadOnlyList<EditorPriority> PriorityOptions { get; }

    public ObservableCollection<string> SuggestedTags { get; } = [];

    [ObservableProperty] private string _title = string.Empty;

    [ObservableProperty] private string _notes = string.Empty;

    [ObservableProperty] private EditorPriority _selectedPriority = null!;

    [ObservableProperty] private DateTime? _dueDate;

    [ObservableProperty] private string _dueTime = string.Empty;

    [ObservableProperty] private string _tagsText = string.Empty;

    [ObservableProperty] private bool _detailsExpanded;

    [ObservableProperty] private string _titleError = string.Empty;

    [ObservableProperty] private string _notesError = string.Empty;

    [ObservableProperty] private string _timeError = string.Empty;

    [ObservableProperty] private string _tagsError = string.Empty;

    [ObservableProperty] private string _generalError = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand))]
    private bool _isSaving;

    partial void OnTagsTextChanged(string value) => RefreshSuggestions();

    partial void OnTitleChanged(string value)
    {
        if (TitleError.Length > 0)
            TitleError = string.Empty; // the message was about the old text
    }

    private void RefreshSuggestions()
    {
        var typed = TagParser.Split(TagsText);
        var suggestions = _knownTags.Where(t => !typed.Contains(t, StringComparer.OrdinalIgnoreCase)).Take(8).ToList();
        SuggestedTags.Clear();
        foreach (var tag in suggestions)
            SuggestedTags.Add(tag);
    }

    // ================================================================ commands

    private bool CanSave() => !IsSaving;

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync()
    {
        ClearErrors();

        if (!TryReadDueTime(out var dueTime))
            return;

        var draft = new TodoDraft(
            Title,
            Notes,
            SelectedPriority.Value,
            DueDate is { } date ? DateOnly.FromDateTime(date) : null,
            dueTime,
            TagParser.Split(TagsText));

        var validation = draft.Validate();
        if (!validation.IsValid)
        {
            ShowErrors(validation.Errors);
            return;
        }

        IsSaving = true;
        try
        {
            if (_existing is null)
                await _todos.CreateAsync(validation.Draft);
            else
                await _todos.UpdateAsync(_existing.Id, validation.Draft);

            _close(true);
        }
        catch (TodoValidationException ex)
        {
            ShowErrors(ex.Errors);
        }
        catch (TodoNotFoundException)
        {
            GeneralError = "This task was deleted in another window, so it can't be saved. Close this window and add it again if you still need it.";
        }
        catch (TodoStorageException ex)
        {
            GeneralError = ex.Message;
        }
        catch (Exception ex)
        {
            _log.Error("Unexpected error while saving a task.", ex);
            GeneralError = "Something unexpected went wrong and the task was not saved. Details were written to the log.";
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private void Cancel() => _close(false);

    [RelayCommand]
    private void SetDueToday() => DueDate = _todos.LocalNow.Date;

    [RelayCommand]
    private void SetDueTomorrow() => DueDate = _todos.LocalNow.Date.AddDays(1);

    [RelayCommand]
    private void SetDueNextWeek() => DueDate = _todos.LocalNow.Date.AddDays(7);

    [RelayCommand]
    private void ClearDue()
    {
        DueDate = null;
        DueTime = string.Empty;
    }

    [RelayCommand]
    private void AddTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return;

        TagsText = TagParser.Join(TagParser.Split(TagsText).Append(tag));
    }

    // ================================================================ helpers

    private bool TryReadDueTime(out TimeOnly? dueTime)
    {
        dueTime = null;
        var text = DueTime?.Trim() ?? string.Empty;
        if (text.Length == 0)
            return true;

        if (TimeOnly.TryParseExact(text, new[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            dueTime = parsed;
            return true;
        }

        TimeError = "Use 24-hour time, like 17:30.";
        DetailsExpanded = true;
        return false;
    }

    private void ClearErrors()
    {
        TitleError = NotesError = TimeError = TagsError = GeneralError = string.Empty;
    }

    private void ShowErrors(IEnumerable<TodoValidationError> errors)
    {
        foreach (var error in errors)
        {
            switch (error.Field)
            {
                case "Title":
                    TitleError = error.Message;
                    break;
                case "Notes":
                    NotesError = error.Message;
                    DetailsExpanded = true;
                    break;
                case "DueTime":
                    TimeError = error.Message;
                    DetailsExpanded = true;
                    break;
                case "Tags":
                    TagsError = error.Message;
                    DetailsExpanded = true;
                    break;
                default:
                    GeneralError = error.Message;
                    break;
            }
        }
    }
}
