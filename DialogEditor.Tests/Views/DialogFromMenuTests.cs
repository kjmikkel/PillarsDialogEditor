using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DialogEditor.Avalonia.Shared;
using DialogEditor.Avalonia.Views;
using DialogEditor.Tests.Helpers;
using DialogEditor.ViewModels.Resources;

namespace DialogEditor.Tests.Views;

/// <summary>
/// GitHub issue 388: Enter and Esc did nothing in a dialog opened from a menu. The menu closes after the
/// dialog has opened, and Avalonia then gives the focus back to the window behind if nothing holds it,
/// so the keys went there. Real clicks here: opening the dialog from code never showed it.
/// </summary>
public class DialogFromMenuTests
{
    public DialogFromMenuTests()
    {
        Loc.Configure(new StubStringProvider());
        WindowKeys.Register();
    }

    private static void ClickOn(Control target)
    {
        var top = TopLevel.GetTopLevel(target)!;
        var at = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), top)!.Value;
        top.MouseMove(at);
        top.MouseDown(at, MouseButton.Left);
        top.MouseUp(at, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void Press(Window window, Key key, PhysicalKey physical)
    {
        window.KeyPress(key, RawInputModifiers.None, physical, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void FromAMenu<T>(Func<T> create, Action<T> check) where T : Window
    {
        var item = new MenuItem { Header = "Close" };
        var file = new MenuItem { Header = "File", Items = { item } };
        var box = new TextBox();
        var main = new Window { Width = 600, Height = 400, Content = new StackPanel { Children = { new Menu { Items = { file } }, box } } };
        T? dialog = null;
        item.Click += (_, _) => { dialog = create(); _ = dialog.ShowDialog(main); };
        main.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            box.Focus();
            ClickOn(file);
            ClickOn(item);
            Assert.True(dialog is { IsVisible: true });
            check(dialog!);
        }
        finally { dialog?.Close(); main.Close(); }
    }

    [AvaloniaFact]
    public void Esc_PressesTheCancelButton() => FromAMenu(() => new UnsavedChangesDialog("x"), dialog =>
    {
        Press(dialog, Key.Escape, PhysicalKey.Escape);
        Assert.False(dialog.IsVisible);
        Assert.Equal(UnsavedChangesResult.Cancel, dialog.Result);
    });

    [AvaloniaFact]
    public void Enter_PressesTheDefaultButton() => FromAMenu(() => new UnsavedChangesDialog("x"), dialog =>
    {
        Press(dialog, Key.Enter, PhysicalKey.Enter);
        Assert.False(dialog.IsVisible);
        Assert.Equal(UnsavedChangesResult.Save, dialog.Result);
    });

    [AvaloniaFact]
    public void Tab_StartsAtTheFirstButton_AndNeverStopsOnTheWindow() => FromAMenu(() => new UnsavedChangesDialog("x"), dialog =>
    {
        var stops = new List<string?>();
        for (var i = 0; i < 4; i++)
        {
            Press(dialog, Key.Tab, PhysicalKey.Tab);
            stops.Add((dialog.FocusManager!.GetFocusedElement() as Control)?.Name);
        }
        Assert.Equal(["SaveButton", "DiscardButton", "CancelButton", "SaveButton"], stops);
    });

    [AvaloniaFact]
    public void ADialogThatPicksItsOwnFocus_KeepsIt() => FromAMenu(() => new LanguageCodeDialog(), dialog =>
        Assert.True(dialog.FindControl<Control>("LanguageCodeBox")!.IsKeyboardFocusWithin));
}
