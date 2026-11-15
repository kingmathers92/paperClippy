using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using PaperClippy.App.Services;
using PaperClippy.Core.Todos;
using PaperClippy.Infrastructure.Diagnostics;

namespace PaperClippy.App.Tasks;

/// <summary>
/// Opens the task windows from anywhere (Gem, the tray, the task window itself) without ever creating a duplicate:
/// there is at most one "My Tasks" window, and at most one editor per task (plus one "new task" editor). Works whether
/// or not the task window is currently open. UI-thread only.
/// </summary>
internal sealed class TaskCoordinator(
    TodoService todos,
    TodoPreferencesRepository preferences,
    MonitorService monitors,
    FileLog log) : IDisposable
{
    private readonly Dictionary<long, TaskEditorWindow> _editors = [];
    private readonly HashSet<long> _openingEditors = [];
    private TaskWindow? _manager;
    private TaskManagerViewModel? _managerViewModel;
    private bool _openingManager;
    private Task _saveChain = Task.CompletedTask;
    private bool _disposed;

    // ================================================================ entry points (all safe to call at any time)

    public void NewTask() => OpenEditor(null);

    public void OpenManager(TodoView? view = null) => RunSafely(() => OpenManagerAsync(view), "open the task window");

    // ================================================================ the task window

    private async Task OpenManagerAsync(TodoView? view)
    {
        if (_manager is not null)
        {
            _managerViewModel?.ShowView(view);
            Bring(_manager);
            return;
        }

        if (_openingManager)
            return;

        _openingManager = true;
        try
        {
            var placement = await preferences.LoadWindowAsync();
            var viewModel = new TaskManagerViewModel(todos, preferences, log);
            viewModel.NewTaskRequested += () => OpenEditor(null);
            viewModel.EditRequested += item => OpenEditor(item);

            var window = new TaskWindow(viewModel);
            window.ApplyPlacement(placement, monitors);
            window.Closing += (_, _) =>
            {
                if (window.CurrentPlacement() is { } current)
                    Enqueue(() => preferences.SaveWindowAsync(current), "Could not save the task window's position.");
            };
            window.Closed += (_, _) =>
            {
                viewModel.Dispose();
                _manager = null;
                _managerViewModel = null;
            };

            _manager = window;
            _managerViewModel = viewModel;
            window.Show();
            Bring(window);

            await viewModel.InitializeAsync(view); // reads the tasks; reports its own problems in the status bar
        }
        finally
        {
            _openingManager = false;
        }
    }

    // ================================================================ the editor

    private void OpenEditor(TodoItem? item) => RunSafely(() => OpenEditorAsync(item), "open the task editor");

    private async Task OpenEditorAsync(TodoItem? item)
    {
        var key = item?.Id ?? 0;
        if (_editors.TryGetValue(key, out var existing))
        {
            Bring(existing);
            return;
        }

        if (!_openingEditors.Add(key))
            return;

        try
        {
            IReadOnlyList<string> tags = [];
            try
            {
                tags = await todos.GetTagsAsync();
            }
            catch (Exception ex)
            {
                log.Warn("Could not load existing tags for the task editor; tag suggestions are unavailable.", ex);
            }

            TaskEditorWindow? window = null;
            var viewModel = new TaskEditorViewModel(todos, item, tags, _ => window?.Close(), log);
            window = new TaskEditorWindow(viewModel);
            if (_manager is { IsLoaded: true })
            {
                window.Owner = _manager;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }

            window.Closed += (_, _) => _editors.Remove(key);
            _editors[key] = window;
            window.Show();
            Bring(window);
        }
        finally
        {
            _openingEditors.Remove(key);
        }
    }

    // ================================================================ helpers

    /// <summary>
    /// Brings a window to the front and gives it keyboard focus. The Topmost flip is the reliable way to do this even when
    /// another application is in front.
    /// </summary>
    private static void Bring(Window window)
    {
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;

        if (!window.IsVisible)
            window.Show();

        window.Activate();
        window.Topmost = true;
        window.Topmost = false;
        window.Focus();
    }

    /// <summary>
    /// Entry points are called from menus and tray clicks, which cannot await. Everything that can fail is handled here:
    /// logged, and shown to the user, so nothing is ever lost silently.
    /// </summary>
    private async void RunSafely(Func<Task> action, string what)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            log.Error($"Could not {what}.", ex);
            MessageBox.Show($"PaperClippy couldn't {what}.\n\n{ex.Message}\n\nDetails were written to:\n{log.Path}", "PaperClippy", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void Enqueue(Func<Task> save, string failureMessage)
    {
        _saveChain = _saveChain
            .ContinueWith(_ => RunSave(save, failureMessage), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default)
            .Unwrap();
    }

    private async Task RunSave(Func<Task> save, string failureMessage)
    {
        try
        {
            await save().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            log.Warn(failureMessage, ex);
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        try
        {
            _saveChain.Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex)
        {
            log.Warn("Timed out waiting for the task window's final save.", ex);
        }
    }
}
