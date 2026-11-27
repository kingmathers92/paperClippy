using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PaperClippy.Core.Todos;
using PaperClippy.Infrastructure.Diagnostics;

namespace PaperClippy.App.Tasks;

public sealed class ViewEntry(TodoView view, string label) : ObservableObject
{
    private int _count;

    public TodoView View { get; } = view;

    public string Label { get; } = label;

    public int Count
    {
        get => _count;
        set => SetProperty(ref _count, value);
    }
}

public sealed record PriorityOption(string Label, TodoPriority? Value);

public sealed record TagOption(string Label, string? Value);

public sealed record SortOption(string Label, TodoSort Value);

/// <summary>
/// State and commands for the "My Tasks" window. It holds no business rules: filtering, sorting, due dates and wording
/// come from the tested Core code, and every change goes through <see cref="TodoService"/>. After each change the list is
/// re-read from the database, which stays the single source of truth.
/// </summary>
public sealed partial class TaskManagerViewModel : ObservableObject, IDisposable
{
    private static readonly TimeSpan StatusLifetime = TimeSpan.FromSeconds(6);

    private readonly TodoService _todos;
    private readonly TodoPreferencesRepository _preferences;
    private readonly FileLog _log;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _transitionTimer;

    private IReadOnlyList<TodoItem> _all = [];
    private bool _loading = true;
    private bool _disposed;

    public TaskManagerViewModel(TodoService todos, TodoPreferencesRepository preferences, FileLog log)
    {
        _todos = todos;
        _preferences = preferences;
        _log = log;

        Views =
        [
            new ViewEntry(TodoView.All, "All Tasks"),
            new ViewEntry(TodoView.Today, "Today"),
            new ViewEntry(TodoView.Upcoming, "Upcoming"),
            new ViewEntry(TodoView.Overdue, "Overdue"),
            new ViewEntry(TodoView.Completed, "Completed"),
        ];

        PriorityOptions =
        [
            new PriorityOption("Any priority", null),
            new PriorityOption("Urgent", TodoPriority.Urgent),
            new PriorityOption("High", TodoPriority.High),
            new PriorityOption("Normal", TodoPriority.Normal),
            new PriorityOption("Low", TodoPriority.Low),
        ];

        SortOptions =
        [
            new SortOption("Manual order", TodoSort.Manual),
            new SortOption("Due date", TodoSort.DueDate),
            new SortOption("Priority", TodoSort.Priority),
            new SortOption("Newest first", TodoSort.Created),
        ];

        TagOptions = [new TagOption("Any tag", null)];

        // Through the generated properties (not the backing fields). _loading is still true here, so no change handler fires.
        SelectedView = Views[0];
        SelectedPriority = PriorityOptions[0];
        SelectedSort = SortOptions[0];
        SelectedTag = TagOptions[0];
        ProgressText = TodoText.ProgressLabel(TodoSummary.Empty);

        _statusTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = StatusLifetime };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            if (!StatusIsError)
                StatusText = string.Empty;
        };

        _transitionTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
        _transitionTimer.Tick += OnTransitionTimer;

        _todos.Changed += OnServiceChanged;
    }

    // ================================================================ state

    public IReadOnlyList<ViewEntry> Views { get; }

    public IReadOnlyList<PriorityOption> PriorityOptions { get; }

    public IReadOnlyList<SortOption> SortOptions { get; }

    public ObservableCollection<TagOption> TagOptions { get; }

    public ObservableCollection<TodoRowViewModel> Rows { get; } = [];

    [ObservableProperty] private ViewEntry _selectedView = null!;

    [ObservableProperty] private string _searchText = string.Empty;

    [ObservableProperty] private PriorityOption _selectedPriority = null!;

    [ObservableProperty] private TagOption _selectedTag = null!;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveDownCommand))]
    private SortOption _selectedSort = null!;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(EditSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(DeleteSelectedCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveUpCommand))]
    [NotifyCanExecuteChangedFor(nameof(MoveDownCommand))]
    private TodoRowViewModel? _selectedRow;

    [ObservableProperty] private string _statusText = string.Empty;

    [ObservableProperty] private bool _statusIsError;

    [ObservableProperty] private string _progressText = string.Empty;

    [ObservableProperty] private double _progressPercent;

    [ObservableProperty] private string _emptyMessage = string.Empty;

    [ObservableProperty] private bool _isEmpty;

    [ObservableProperty] private bool _isLoading;

    [ObservableProperty] private bool _hasFilters;

    // ================================================================ hooks into the window and coordinator

    public event Action? NewTaskRequested;

    public event Action<TodoItem>? EditRequested;

    /// <summary>Supplied by the window: asks the user to confirm a deletion.</summary>
    public Func<TodoItem, bool>? ConfirmDelete { get; set; }

    // ================================================================ loading

    /// <summary>Restores the saved view and sort, then reads the tasks. Never throws: problems become a status message.</summary>
    public async Task InitializeAsync(TodoView? requestedView)
    {
        try
        {
            var saved = await _preferences.LoadPreferencesAsync();
            _loading = true;
            SelectedView = Views.First(v => v.View == (requestedView ?? saved.View));
            SelectedSort = SortOptions.First(s => s.Value == saved.Sort);
        }
        catch (Exception ex)
        {
            _log.Warn("Could not load the task window's saved view and sort; using the defaults.", ex);
        }
        finally
        {
            _loading = false;
        }

        await ReloadAsync();
    }

    /// <summary>Shows a particular view (used by "Today's tasks" / "Overdue tasks"), clearing any filters that could hide results.</summary>
    public void ShowView(TodoView? view)
    {
        if (view is null)
            return;

        _loading = true;
        SearchText = string.Empty;
        SelectedPriority = PriorityOptions[0];
        SelectedTag = TagOptions[0];
        SelectedView = Views.First(v => v.View == view);
        _loading = false;
        ApplyQuery();
        SavePreferences();
    }

    public async Task ReloadAsync()
    {
        if (_disposed)
            return;

        IsLoading = true;
        try
        {
            _all = await _todos.GetAllAsync();
            var now = _todos.LocalNow;
            var summary = TodoSchedule.Summarize(_all, now);

            Views[0].Count = summary.Open + summary.Completed;
            Views[1].Count = summary.DueToday;
            Views[2].Count = summary.Upcoming;
            Views[3].Count = summary.Overdue;
            Views[4].Count = summary.Completed;
            ProgressText = TodoText.ProgressLabel(summary);
            ProgressPercent = TodoText.ProgressPercent(summary);

            RebuildTagOptions();
            ApplyQuery();
            ScheduleTransition(TodoSchedule.NextTransition(_all, now) - now);
        }
        catch (TodoStorageException ex)
        {
            SetStatus(ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            _log.Error("Unexpected error while reading tasks.", ex);
            SetStatus("Something went wrong while reading your tasks. Details were written to the log.", isError: true);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private void RebuildTagOptions()
    {
        var wanted = _all.SelectMany(t => t.Tags).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase).ToList();
        var current = SelectedTag.Value;

        var wasLoading = _loading;
        _loading = true;
        TagOptions.Clear();
        TagOptions.Add(new TagOption("Any tag", null));
        foreach (var tag in wanted)
            TagOptions.Add(new TagOption("#" + tag, tag));

        SelectedTag = TagOptions.FirstOrDefault(o => string.Equals(o.Value, current, StringComparison.OrdinalIgnoreCase)) ?? TagOptions[0];
        _loading = wasLoading;
    }

    private void ApplyQuery()
    {
        var query = new TodoQuery(SelectedView.View, SearchText, SelectedPriority.Value, SelectedTag.Value, SelectedSort.Value);
        var now = _todos.LocalNow;
        var items = TodoFilter.Apply(_all, query, now);
        var keep = SelectedRow?.Id;

        Rows.Clear();
        foreach (var item in items)
            Rows.Add(new TodoRowViewModel(item, now));

        SelectedRow = keep is { } id ? Rows.FirstOrDefault(r => r.Id == id) : null;
        HasFilters = !string.IsNullOrWhiteSpace(SearchText) || SelectedPriority.Value is not null || SelectedTag.Value is not null;
        IsEmpty = Rows.Count == 0;
        EmptyMessage = TodoText.EmptyMessage(SelectedView.View, HasFilters, _all.Count);
    }

    partial void OnSelectedViewChanged(ViewEntry value)
    {
        if (_loading)
            return;

        ApplyQuery();
        SavePreferences();
    }

    partial void OnSelectedSortChanged(SortOption value)
    {
        if (_loading)
            return;

        ApplyQuery();
        SavePreferences();
    }

    partial void OnSearchTextChanged(string value)
    {
        if (!_loading)
            ApplyQuery();
    }

    partial void OnSelectedPriorityChanged(PriorityOption value)
    {
        if (!_loading)
            ApplyQuery();
    }

    partial void OnSelectedTagChanged(TagOption value)
    {
        if (!_loading)
            ApplyQuery();
    }

    // ================================================================ commands

    private bool HasSelection() => SelectedRow is not null;

    [RelayCommand]
    private void NewTask() => NewTaskRequested?.Invoke();

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void EditSelected()
    {
        if (SelectedRow is { } row)
            EditRequested?.Invoke(row.Item);
    }

    [RelayCommand]
    private async Task ToggleCompletedAsync(TodoRowViewModel? row)
    {
        if (row is null)
            return;

        try
        {
            var updated = await _todos.SetCompletedAsync(row.Id, !row.IsCompleted);
            SetStatus(updated.IsCompleted ? $"Completed \"{updated.Title}\"." : $"Reopened \"{updated.Title}\".", isError: false);
        }
        catch (TodoNotFoundException)
        {
            SetStatus("That task no longer exists.", isError: true);
            await ReloadAsync();
        }
        catch (TodoStorageException ex)
        {
            SetStatus(ex.Message, isError: true);
            await ReloadAsync(); // put the checkbox back to what is actually saved
        }
        catch (Exception ex)
        {
            _log.Error("Unexpected error while completing a task.", ex);
            SetStatus("Something went wrong and the task was not changed. Details were written to the log.", isError: true);
            await ReloadAsync();
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteSelectedAsync()
    {
        if (SelectedRow is not { } row)
            return;

        if (ConfirmDelete?.Invoke(row.Item) != true)
            return;

        var index = Rows.IndexOf(row);
        try
        {
            await _todos.DeleteAsync(row.Id);
            SetStatus($"Deleted \"{row.Title}\".", isError: false);
            if (Rows.Count > 0)
                SelectedRow = Rows[Math.Min(index, Rows.Count - 1)]; // keep the keyboard flow going on the neighbour
        }
        catch (TodoNotFoundException)
        {
            SetStatus("That task was already deleted.", isError: true);
            await ReloadAsync();
        }
        catch (TodoStorageException ex)
        {
            SetStatus(ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            _log.Error("Unexpected error while deleting a task.", ex);
            SetStatus("Something went wrong and the task was not deleted. Details were written to the log.", isError: true);
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task MoveUpAsync() => MoveAsync(-1);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task MoveDownAsync() => MoveAsync(+1);

    private async Task MoveAsync(int direction)
    {
        if (SelectedRow is not { } row)
            return;

        if (SelectedSort.Value != TodoSort.Manual)
        {
            SetStatus("Switch Sort to \"Manual order\" to rearrange tasks.", isError: false);
            return;
        }

        var order = TodoOrdering.SwapWithNeighbour(_all, Rows.Select(r => r.Item).ToList(), row.Id, direction);
        if (order is null)
        {
            SetStatus(direction < 0 ? "It's already at the top." : "It's already at the bottom.", isError: false);
            return;
        }

        try
        {
            await _todos.ReorderAsync(order);
            SelectedRow = Rows.FirstOrDefault(r => r.Id == row.Id);
        }
        catch (TodoStorageException ex)
        {
            SetStatus(ex.Message, isError: true);
        }
        catch (Exception ex)
        {
            _log.Error("Unexpected error while re-ordering tasks.", ex);
            SetStatus("Something went wrong and the order was not changed. Details were written to the log.", isError: true);
        }
    }

    [RelayCommand]
    private void ClearFilters()
    {
        _loading = true;
        SearchText = string.Empty;
        SelectedPriority = PriorityOptions[0];
        SelectedTag = TagOptions[0];
        _loading = false;
        ApplyQuery();
    }

    [RelayCommand]
    private Task RefreshAsync() => ReloadAsync();

    // ================================================================ reacting to changes made anywhere

    // The service raises this on whichever thread finished the work (the editor window, Gem, ...): hop to the UI thread.
    private void OnServiceChanged(TodoChange change)
    {
        if (_disposed)
            return;

        _dispatcher.InvokeAsync(ReloadAsync);
    }

    private void ScheduleTransition(TimeSpan untilNextChange)
    {
        _transitionTimer.Stop();
        // One-shot timer for the moment a task turns overdue or midnight passes, so labels stay right without polling.
        _transitionTimer.Interval = untilNextChange < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : untilNextChange + TimeSpan.FromSeconds(1);
        _transitionTimer.Start();
    }

    private async void OnTransitionTimer(object? sender, EventArgs e)
    {
        _transitionTimer.Stop();
        await ReloadAsync(); // handles its own errors
    }

    // ================================================================ status and preferences

    private void SetStatus(string text, bool isError)
    {
        StatusIsError = isError;
        StatusText = text;
        _statusTimer.Stop();
        if (!isError)
            _statusTimer.Start();
    }

    private async void SavePreferences()
    {
        try
        {
            await _preferences.SavePreferencesAsync(new TodoUiPreferences(SelectedView.View, SelectedSort.Value));
        }
        catch (Exception ex)
        {
            _log.Warn("Could not save the task window's view and sort.", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _todos.Changed -= OnServiceChanged;
        _statusTimer.Stop();
        _transitionTimer.Stop();
    }
}
