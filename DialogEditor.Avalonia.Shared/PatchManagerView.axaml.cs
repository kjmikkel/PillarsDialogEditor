using System;
using Avalonia.Controls;
using Avalonia.Input;

namespace DialogEditor.Avalonia.Shared;

public partial class PatchManagerView : UserControl
{
    public PatchManagerView()
    {
        InitializeComponent();
        ConflictScroller.KeyDown += ConflictScroller_KeyDown;
        // While mods overlap, the summary's heading is the only place the status shows (the footer
        // hides its copy), so a new status must not stay scrolled out of view.
        ConflictStatus.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty) ConflictScroller.ScrollToHome();
        };
    }

    // ScrollViewer itself only handles Page Up/Down. The overlap rows are plain text with nothing
    // to focus, so without these the arrow keys would do nothing here.
    private void ConflictScroller_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        Action? scroll = e.Key switch
        {
            Key.Up   => ConflictScroller.LineUp,
            Key.Down => ConflictScroller.LineDown,
            Key.Home => ConflictScroller.ScrollToHome,
            Key.End  => ConflictScroller.ScrollToEnd,
            _        => null,
        };
        if (scroll is null) return;
        scroll();
        e.Handled = true;
    }
}
