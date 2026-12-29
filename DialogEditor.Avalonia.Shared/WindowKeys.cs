using Avalonia.Controls;

namespace DialogEditor.Avalonia.Shared;

/// <summary>
/// Makes sure a window that has just opened is the one that gets the keys (GitHub issue 388).
///
/// A menu item runs its command before its menu closes. When the menu does close, Avalonia looks for
/// the focused element and, finding none, focuses the menu's own item in the window behind. A dialog that
/// focused nothing as it opened then never saw a key: Enter, Esc and Tab all went to the window it covers.
///
/// So a window that opens without focusing anything takes the focus itself. The window, not its default
/// button: Tab still starts at the first control and Space presses nothing by surprise.
/// </summary>
public static class WindowKeys
{
    private static bool _registered;

    /// Call once per app, next to <c>WindowSizing.Register()</c>.
    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        // WindowOpenedEvent comes before Opened (see WindowSizing), so this Opened handler runs after
        // the window's own, which is where a dialog focuses its text box.
        Window.WindowOpenedEvent.AddClassHandler(typeof(Window), (s, _) =>
        {
            var window = (Window)s!;
            window.Opened -= TakeFocus;   // a window that is hidden and shown again
            window.Opened += TakeFocus;
        });
    }

    private static void TakeFocus(object? sender, EventArgs e)
    {
        if (sender is not Window { IsKeyboardFocusWithin: false } window) return;
        // Focusable only for this moment: a window that stayed focusable would be a stop on the Tab
        // round, and a click on its empty area would take the focus out of a text box.
        window.Focusable = true;
        window.Focus();
        window.Focusable = false;
    }
}
