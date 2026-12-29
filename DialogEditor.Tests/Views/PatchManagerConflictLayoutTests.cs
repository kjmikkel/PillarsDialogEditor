using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DialogEditor.Avalonia.Shared;
using DialogEditor.Avalonia.Shared.Services;
using DialogEditor.Avalonia.Shared.Theming;
using DialogEditor.Avalonia.Views;
using DialogEditor.Patch;
using DialogEditor.Tests.Helpers;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Resources;

namespace DialogEditor.Tests.Views;

/// <summary>
/// UI/UX pass 2026-12-29, finding F-1: the conflict summary had no height limit, so with about
/// 30 overlaps it covered the mod list and pushed Install mods off the bottom of the window.
/// Laid out in both real host windows: the standalone patcher's settings bar leaves the view
/// less room than the editor's Patch Manager does.
/// </summary>
public class PatchManagerConflictLayoutTests
{
    private const int ConflictCount = 30;

    private sealed record Shown(Window Window, PatchManagerView View, PatchManagerViewModel Vm);

    private static DialogProject Mod(string name, int conflicts) =>
        DialogProject.Empty(name).WithPatch(
            new ConversationPatch("companion_eder_hub", ConversationPatch.CurrentSchemaVersion, [], [],
                [.. Enumerable.Range(1, conflicts).Select(id => new NodeModification(id,
                    new Dictionary<string, FieldChange> { ["DefaultText"] = new("old", name) }, [], []))]));

    private static void WithPatchManager(bool standalone, double scale, Action<Shown> check,
                                         int conflicts = ConflictCount)
    {
        Loc.Configure(new AvaloniaStringProvider());
        var vm = new PatchManagerViewModel(new StubFolderPicker(), new StubFilePicker());
        vm.Entries.Add(new PatchEntryViewModel("first.dialogpack", Mod("First mod", conflicts)));
        vm.Entries.Add(new PatchEntryViewModel("second.dialogpack", Mod("Second mod", conflicts)));
        vm.BackupStatusText = Loc.Get("PatchManager_NoModsInstalled");
        Assert.Equal(conflicts, vm.Conflicts.Count);

        Window window = standalone ? new DialogEditor.PatchManager.MainWindow() : new PatchManagerWindow();
        window.DataContext = vm;
        // The test app is the editor, which lacks the standalone patcher's own strings; without
        // them its settings bar is blank and shorter than the real one.
        if (standalone)
            window.Resources.MergedDictionaries.Add(new ResourceInclude((Uri?)null)
                { Source = new Uri("avares://DialogEditor.PatchManager/Resources/Strings.axaml") });
        // Hold the window at its design size: at 200% it would normally grow, but a small screen
        // (or the user) can keep it this short. ClampOnly in case another test registered WindowSizing.
        WindowSizing.SetMode(window, WindowSizingMode.ClampOnly);
        Assert.Equal((640, 580), (window.Width, window.Height));
        try
        {
            new FontScaleApplier().Apply(scale);
            window.Show();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.Equal(new Size(640, 580), window.ClientSize);
            check(new Shown(window, window.GetVisualDescendants().OfType<PatchManagerView>().Single(), vm));
        }
        finally
        {
            window.Close();
            new FontScaleApplier().Apply(1.0);
        }
    }

    private static Rect InWindow(Shown s, Visual v) =>
        new Rect(v.Bounds.Size).TransformToAABB(v.TransformToVisual(s.Window)!.Value);

    private static ItemsControl ListOf(Shown s, object items) =>
        s.View.GetVisualDescendants().OfType<ItemsControl>().Single(i => ReferenceEquals(i.ItemsSource, items));

    private static ScrollViewer? ConflictScroller(Shown s) =>
        ListOf(s, s.Vm.OverlapGroups).FindAncestorOfType<ScrollViewer>();

    // Collapsed, thirty overlaps between two mods are three short rows (issue 390).
    private static void OpenDetails(Shown s)
    {
        s.View.GetVisualDescendants().OfType<Expander>().Single().IsExpanded = true;
        Dispatcher.UIThread.RunJobs();
        s.Window.UpdateLayout();
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ManyConflicts_TheSummaryFitsWithoutScrolling_UntilDetailsIsOpened(bool standalone) =>
        WithPatchManager(standalone, 1.0, s =>
        {
            var scroller = ConflictScroller(s)!;
            Assert.True(scroller.Extent.Height <= scroller.Viewport.Height,
                        $"the summary is {scroller.Extent.Height} px in {scroller.Viewport.Height}");
            OpenDetails(s);
            Assert.True(scroller.Extent.Height > scroller.Viewport.Height);
        });

    [AvaloniaFact]
    public void Details_AreNamedAfterTheirMods_AndExplained() =>
        WithPatchManager(standalone: true, 1.0, s =>
        {
            var details = s.View.GetVisualDescendants().OfType<Expander>().Single();
            var button  = details.GetVisualDescendants().OfType<ToggleButton>().Single();
            Assert.Equal(s.Vm.OverlapGroups[0].DetailsName, AutomationProperties.GetName(button));
            Assert.Equal(Loc.Get("ToolTip_PatchOverlapDetails"), ToolTip.GetTip(details));
            Assert.Equal(Loc.Get("ToolTip_PatchOverlapDetails"), AutomationProperties.GetHelpText(button));
        });

    [AvaloniaTheory]
    [InlineData(false, 1.0)]
    [InlineData(false, 2.0)]
    [InlineData(true, 1.0)]
    [InlineData(true, 2.0)]
    public void ManyConflicts_InstallModsStaysInsideTheWindow(bool standalone, double scale) =>
        WithPatchManager(standalone, scale, s =>
        {
            var install = s.View.GetVisualDescendants().OfType<Button>()
                           .Single(b => ReferenceEquals(b.Command, s.Vm.ApplyCommand));
            var bounds = InWindow(s, install);
            Assert.True(bounds.Height > 0 && new Rect(s.Window.ClientSize).Contains(bounds),
                        $"Install mods is at {bounds}, the window is {s.Window.ClientSize}");
        });

    // Usable = you can tell which mod you are looking at. At 200% this window has no room for a
    // whole 137 px row beside the overlaps, so the row's third line may need scrolling there.
    [AvaloniaTheory]
    [InlineData(false, 1.0)]
    [InlineData(false, 2.0)]
    [InlineData(true, 1.0)]
    [InlineData(true, 2.0)]
    public void ManyConflicts_ModListStillShowsAMod(bool standalone, double scale) =>
        WithPatchManager(standalone, scale, s =>
        {
            var list   = ListOf(s, s.Vm.Entries);
            var row    = list.ContainerFromIndex(0)!;
            var seen   = InWindow(s, list.FindAncestorOfType<ScrollViewer>()!);
            var needed = scale == 1.0
                ? InWindow(s, row)
                : InWindow(s, row.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "first.dialogpack"));
            Assert.True(needed.Height > 0 && seen.Bottom >= needed.Bottom,
                        $"the mod list ends at {seen.Bottom}, but should show down to {needed.Bottom}");
        });

    // A ScrollViewer leaves its own Padding out of the height it asks for and scrolls through, so with
    // padding on it a short list lost its last row and a long one could never be scrolled to its end.
    [AvaloniaTheory]
    [InlineData(false, 1)]
    [InlineData(false, 4)]
    [InlineData(true, 1)]
    [InlineData(true, 4)]
    public void FewConflicts_AreAllReadableWithTheDetailsOpen(bool standalone, int conflicts) =>
        WithPatchManager(standalone, 1.0, s =>
        {
            OpenDetails(s);
            ConflictScroller(s)!.ScrollToEnd();
            Dispatcher.UIThread.RunJobs();
            AssertLastOverlapIsInView(s);
        }, conflicts);

    [AvaloniaTheory]
    [InlineData(false, 1.0)]
    [InlineData(false, 2.0)]
    [InlineData(true, 1.0)]
    [InlineData(true, 2.0)]
    public void ManyConflicts_TheLastOneCanBeScrolledIntoView(bool standalone, double scale) =>
        WithPatchManager(standalone, scale, s =>
        {
            OpenDetails(s);
            FocusedConflictScroller(s);
            Press(s, PhysicalKey.End);
            AssertLastOverlapIsInView(s);
        });

    private static void AssertLastOverlapIsInView(Shown s)
    {
        var list = ListOf(s, s.Vm.OverlapGroups[^1].Rows);
        var last = InWindow(s, list.ContainerFromIndex(list.ItemCount - 1)!);
        var seen = InWindow(s, ConflictScroller(s)!);
        Assert.True(last.Height > 0 && seen.Top <= last.Top && last.Bottom <= seen.Bottom,
                    $"the last overlap is at {last}, but the list shows {seen}");
    }

    [AvaloniaTheory]
    [InlineData(1.0, PhysicalKey.PageDown)]
    [InlineData(2.0, PhysicalKey.PageDown)]
    [InlineData(1.0, PhysicalKey.ArrowDown)]
    [InlineData(1.0, PhysicalKey.End)]
    public void ManyConflicts_OverlapListScrollsFromTheKeyboard(double scale, PhysicalKey down) =>
        WithPatchManager(standalone: true, scale, s =>
        {
            OpenDetails(s);
            var scroller = FocusedConflictScroller(s);

            Press(s, down);
            Assert.True(scroller.Offset.Y > 0, $"{down} did not scroll the overlap list");

            Press(s, down switch
            {
                PhysicalKey.PageDown  => PhysicalKey.PageUp,
                PhysicalKey.ArrowDown => PhysicalKey.ArrowUp,
                _                     => PhysicalKey.Home,
            });
            Assert.Equal(0, scroller.Offset.Y);
        });

    // While mods overlap, this summary is the only place the status is shown (the footer hides
    // its copy), so a new status, such as a failed install, must not stay scrolled out of view.
    [AvaloniaFact]
    public void NewStatus_ScrollsTheSummaryBackToIt() =>
        WithPatchManager(standalone: true, 1.0, s =>
        {
            OpenDetails(s);
            var scroller = FocusedConflictScroller(s);
            Press(s, PhysicalKey.End);
            Assert.True(scroller.Offset.Y > 0);

            s.Vm.StatusText = Loc.Format("PatchManager_ApplyError", "disk full");
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(0, scroller.Offset.Y);
        });

    [AvaloniaFact]
    public void OverlapList_IsNamedAndExplained() =>
        WithPatchManager(standalone: true, 1.0, s =>
        {
            var scroller = ConflictScroller(s)!;
            Assert.Equal(Loc.Get("AutomationName_PatchConflicts"), AutomationProperties.GetName(scroller));
            Assert.Equal(Loc.Get("ToolTip_PatchConflicts"), ToolTip.GetTip(scroller));
            Assert.Equal(Loc.Get("ToolTip_PatchConflicts"), AutomationProperties.GetHelpText(scroller));
            Assert.DoesNotContain("[", Loc.Get("ToolTip_PatchConflicts"));   // not a missing-key marker
        });

    // The badge repeats the text under the mod's name, whichever explanation that is.
    [AvaloniaFact]
    public void OverlapBadge_ExplainsTheSameAsItsRow() =>
        WithPatchManager(standalone: true, 1.0, s =>
        {
            s.Vm.Entries[0].Overlap = PatchEntryOverlap.Removes;
            Dispatcher.UIThread.RunJobs();
            var badge = ListOf(s, s.Vm.Entries).ContainerFromIndex(0)!.GetVisualDescendants()
                        .OfType<TextBlock>().First(t => t.Text == "⚠");
            Assert.True(badge.IsVisible);
            Assert.Equal(s.Vm.Entries[0].StatusText, ToolTip.GetTip(badge));
        });

    private static ScrollViewer FocusedConflictScroller(Shown s)
    {
        var scroller = ConflictScroller(s);
        Assert.NotNull(scroller);
        Assert.True(scroller!.Focus(NavigationMethod.Tab), "the overlap list can't take keyboard focus");
        return scroller;
    }

    private static void Press(Shown s, PhysicalKey key)
    {
        s.Window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }
}
