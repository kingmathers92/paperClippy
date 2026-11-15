using PaperClippy.Core.Settings;

namespace PaperClippy.Core.Todos;

/// <summary>What the task window remembers between sessions.</summary>
public sealed record TodoUiPreferences(TodoView View = TodoView.All, TodoSort Sort = TodoSort.Manual)
{
    public TodoUiPreferences Sanitized() => this with
    {
        View = Enum.IsDefined(View) ? View : TodoView.All,
        Sort = Enum.IsDefined(Sort) ? Sort : TodoSort.Manual,
    };
}

/// <summary>Where the task window was last (position in physical pixels, size in device-independent pixels).</summary>
public sealed record TodoWindowPlacement(double? X = null, double? Y = null, double Width = 880, double Height = 620)
{
    public const double MinWidth = 640;
    public const double MinHeight = 420;
    public const double MaxSize = 10000;

    public TodoWindowPlacement Sanitized()
    {
        var hasPosition = X is { } x && Y is { } y && double.IsFinite(x) && double.IsFinite(y);
        return this with
        {
            X = hasPosition ? X : null,
            Y = hasPosition ? Y : null,
            Width = double.IsFinite(Width) ? Math.Clamp(Width, MinWidth, MaxSize) : 880,
            Height = double.IsFinite(Height) ? Math.Clamp(Height, MinHeight, MaxSize) : 620,
        };
    }
}

/// <summary>Loads and saves the task window's preferences. Unreadable or hand-edited values fall back to defaults.</summary>
public sealed class TodoPreferencesRepository(ISettingsStore store)
{
    public const string PreferencesKey = "todos.ui";
    public const string WindowKey = "todos.window";

    public async Task<TodoUiPreferences> LoadPreferencesAsync(CancellationToken cancellationToken = default)
        => (await store.GetAsync<TodoUiPreferences>(PreferencesKey, cancellationToken).ConfigureAwait(false) ?? new TodoUiPreferences()).Sanitized();

    public Task SavePreferencesAsync(TodoUiPreferences preferences, CancellationToken cancellationToken = default)
        => store.SetAsync(PreferencesKey, preferences.Sanitized(), cancellationToken);

    public async Task<TodoWindowPlacement> LoadWindowAsync(CancellationToken cancellationToken = default)
        => (await store.GetAsync<TodoWindowPlacement>(WindowKey, cancellationToken).ConfigureAwait(false) ?? new TodoWindowPlacement()).Sanitized();

    public Task SaveWindowAsync(TodoWindowPlacement placement, CancellationToken cancellationToken = default)
        => store.SetAsync(WindowKey, placement.Sanitized(), cancellationToken);
}
