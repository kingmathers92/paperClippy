using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using PaperClippy.App.Interop;
using PaperClippy.App.Services;
using PaperClippy.Core.Geometry;
using PaperClippy.Core.Todos;

namespace PaperClippy.App.Tasks;

/// <summary>The "My Tasks" window. Code-behind only wires input (keys, clicks, context menu) to view-model commands.</summary>
public partial class TaskWindow : Window
{
    private readonly TaskManagerViewModel _viewModel;

    public TaskWindow(TaskManagerViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.ConfirmDelete = ConfirmDelete;
    }

    internal void ApplyPlacement(TodoWindowPlacement placement, MonitorService monitors)
    {
        Width = placement.Width;
        Height = placement.Height;

        if (placement.X is not { } x || placement.Y is not { } y)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        var handle = new WindowInteropHelper(this).EnsureHandle();
        MoveTo(handle, x, y);

        // Pull it back onto a monitor if the saved spot no longer exists (unplugged display, resolution change).
        if (NativeMethods.GetWindowRect(handle, out var r))
        {
            var rect = new RectD(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
            var safe = ScreenPlacement.EnsureVisible(rect, monitors.GetLayout().WorkAreas);
            if (safe != rect)
                MoveTo(handle, safe.X, safe.Y);
        }
    }

    /// <summary>Position in physical pixels and size in DIPs, or null while minimised/maximised (so a normal size is never overwritten).</summary>
    internal TodoWindowPlacement? CurrentPlacement()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (WindowState != WindowState.Normal || handle == IntPtr.Zero || !NativeMethods.GetWindowRect(handle, out var r))
            return null;

        return new TodoWindowPlacement(r.Left, r.Top, ActualWidth, ActualHeight);
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    private static void MoveTo(IntPtr handle, double x, double y)
        => NativeMethods.SetWindowPos(handle, IntPtr.Zero, (int)Math.Round(x), (int)Math.Round(y), 0, 0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);

    private bool ConfirmDelete(TodoItem item)
        => MessageBox.Show(
               this,
               $"Delete \"{item.Title}\"?\n\nThis can't be undone.",
               "Delete task",
               MessageBoxButton.YesNo,
               MessageBoxImage.Question,
               MessageBoxResult.No) == MessageBoxResult.Yes;

    // ------------------------------------------------------------------ keyboard

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            FocusSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && SearchBox.IsKeyboardFocused && SearchBox.Text.Length > 0)
        {
            _viewModel.SearchText = string.Empty; // Esc clears the search first, like most list UIs
            e.Handled = true;
        }
    }

    private void OnTaskListKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter when _viewModel.EditSelectedCommand.CanExecute(null):
                _viewModel.EditSelectedCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.Delete when _viewModel.DeleteSelectedCommand.CanExecute(null):
                _viewModel.DeleteSelectedCommand.Execute(null);
                e.Handled = true;
                break;

            case Key.Space when _viewModel.SelectedRow is { } row:
                _viewModel.ToggleCompletedCommand.Execute(row);
                e.Handled = true;
                break;
        }
    }

    // ------------------------------------------------------------------ mouse

    private void OnCheckBoxClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: TodoRowViewModel row })
            _viewModel.ToggleCompletedCommand.Execute(row);
    }

    private void OnRowDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: TodoRowViewModel } && e.OriginalSource is not CheckBox)
        {
            _viewModel.EditSelectedCommand.Execute(null);
            e.Handled = true;
        }
    }

    // Right-click selects the row first, so the context menu always acts on what the user sees under the pointer.
    private void OnRowRightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem item)
            item.IsSelected = true;
    }

    // ------------------------------------------------------------------ context menu

    private void OnRowEdit(object sender, RoutedEventArgs e) => _viewModel.EditSelectedCommand.Execute(null);

    private void OnRowToggle(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedRow is { } row)
            _viewModel.ToggleCompletedCommand.Execute(row);
    }

    private void OnRowMoveUp(object sender, RoutedEventArgs e) => _viewModel.MoveUpCommand.Execute(null);

    private void OnRowMoveDown(object sender, RoutedEventArgs e) => _viewModel.MoveDownCommand.Execute(null);

    private void OnRowDelete(object sender, RoutedEventArgs e) => _viewModel.DeleteSelectedCommand.Execute(null);
}
