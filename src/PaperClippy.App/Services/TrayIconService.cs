using System;
using PaperClippy.App.Mascot;
using PaperClippy.App.Tasks;
using PaperClippy.Core.Todos;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace PaperClippy.App.Services;

/// <summary>
/// The system-tray presence. Uses the classic WinForms NotifyIcon (native, no extra dependency).
/// Only items that actually work are listed; more arrive with their features in later milestones.
/// </summary>
internal sealed class TrayIconService : IDisposable
{
    private readonly MascotHost _mascot;
    private readonly TaskCoordinator _tasks;
    private readonly Drawing.Icon _icon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly WinForms.ToolStripMenuItem _toggleItem;
    private readonly WinForms.ToolStripMenuItem _quietItem;
    private readonly WinForms.ToolStripMenuItem _focusItem;
    private readonly WinForms.NotifyIcon _notifyIcon;
    private bool _disposed;

    public TrayIconService(MascotHost mascot, TaskCoordinator tasks)
    {
        _mascot = mascot;
        _tasks = tasks;

        WinForms.Application.EnableVisualStyles();
        _icon = GemIcon.Create();

        _toggleItem = new WinForms.ToolStripMenuItem("Hide Gem", null, (_, _) => _mascot.Toggle());
        var resetItem = new WinForms.ToolStripMenuItem("Bring Gem to the Corner", null, (_, _) => _mascot.ResetPosition());
        var newTaskItem = new WinForms.ToolStripMenuItem("New Task...", null, (_, _) => _tasks.NewTask());
        var myTasksItem = new WinForms.ToolStripMenuItem("My Tasks", null, (_, _) => _tasks.OpenManager());
        var todayItem = new WinForms.ToolStripMenuItem("Today's Tasks", null, (_, _) => _tasks.OpenManager(TodoView.Today));
        var overdueItem = new WinForms.ToolStripMenuItem("Overdue Tasks", null, (_, _) => _tasks.OpenManager(TodoView.Overdue));
        _quietItem = new WinForms.ToolStripMenuItem("Quiet mode", null, (_, _) => _mascot.SetQuietMode(!_mascot.QuietMode));
        var settingsItem = new WinForms.ToolStripMenuItem("Gem Settings…", null, (_, _) => _mascot.OpenSettings());
        _focusItem = new WinForms.ToolStripMenuItem("Don't take keyboard focus (experimental)", null, (_, _) => _mascot.SetKeepFocus(!_mascot.KeepFocus))
        {
            ToolTipText = "Keeps the window you were typing in active when you click Gem. Turn off if clicking Gem misbehaves.",
        };
        var exitItem = new WinForms.ToolStripMenuItem("Exit PaperClippy", null, (_, _) => System.Windows.Application.Current.Shutdown());

        _menu = new WinForms.ContextMenuStrip { ShowItemToolTips = true };
        _menu.Items.AddRange(new WinForms.ToolStripItem[]
        {
            _toggleItem,
            resetItem,
            new WinForms.ToolStripSeparator(),
            newTaskItem,
            myTasksItem,
            todayItem,
            overdueItem,
            new WinForms.ToolStripSeparator(),
            _quietItem,
            settingsItem,
            _focusItem,
            new WinForms.ToolStripSeparator(),
            exitItem,
        });
        _menu.Opening += (_, _) =>
        {
            _toggleItem.Text = _mascot.IsVisible ? "Hide Gem" : "Show Gem";
            _quietItem.Checked = _mascot.QuietMode;
            _focusItem.Checked = _mascot.KeepFocus;
        };

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _icon,
            Text = "PaperClippy",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _notifyIcon.MouseDoubleClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left)
                _mascot.Toggle();
        };
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        // Hide first, otherwise Windows leaves a ghost icon in the tray until the mouse passes over it.
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
    }
}
