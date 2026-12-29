using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DialogEditor.Avalonia.Views;
using DialogEditor.Core.Models;
using DialogEditor.Tests.Helpers;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Resources;

namespace DialogEditor.Tests.Views;

/// GitHub issue 388: Enter presses OK in the condition and script editors. A default button is pressed
/// without taking focus, so whatever is still being typed must already be in the row.
public class EditorEnterKeyTests
{
    public EditorEnterKeyTests() => Loc.Configure(new StubStringProvider());

    private static void TypeThenEnter(Window window, TextBox box, string text)
    {
        box.Focus();
        box.SelectAll();
        window.KeyTextInput(text);
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
    }

    private static TextBox BoxHolding(Window window, string text) =>
        window.GetVisualDescendants().OfType<TextBox>().First(b => b.IsEffectivelyVisible && b.Text == text);

    [AvaloniaFact]
    public void ScriptEditor_EnterInAParameterBox_SavesWhatWasTyped()
    {
        IReadOnlyList<ScriptCall>? saved = null;
        var vm = new ScriptEditorViewModel("Node 1", [new ScriptCall("Void NoSuchScript(String)", ["before"], ScriptCategory.Enter)], s => saved = s);
        var window = new ScriptEditorWindow(vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        TypeThenEnter(window, BoxHolding(window, "before"), "after");

        Assert.Equal("after", Assert.Single(Assert.Single(saved!).Parameters));
        Assert.False(window.IsVisible);
    }

    [AvaloniaFact]
    public void ConditionEditor_EnterInAParameterBox_SavesWhatWasTyped()
    {
        IReadOnlyList<ConditionNode>? saved = null;
        var vm = new ConditionEditorViewModel("Node 1",
            [new ConditionLeaf("Boolean NoSuchCondition(String)", ["before"], false, "And")], c => saved = c);
        var window = new ConditionEditorWindow(vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();

        TypeThenEnter(window, BoxHolding(window, "before"), "after");

        Assert.Equal("after", Assert.Single(Assert.IsType<ConditionLeaf>(Assert.Single(saved!)).Parameters));
        Assert.False(window.IsVisible);
    }

    // Someone who types a script's name and presses Enter wants that script, not to close the window
    // without it.
    [AvaloniaFact]
    public void ScriptEditor_EnterInTheAddBox_AddsTheScript_AndStaysOpen()
    {
        var vm = new ScriptEditorViewModel("Node 1", [], _ => { });
        var window = new ScriptEditorWindow(vm);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var box = window.GetVisualDescendants().OfType<AutoCompleteBox>().First()
                .GetVisualDescendants().OfType<TextBox>().First();
            box.Focus();
            window.KeyTextInput("Void MyScript()");
            Dispatcher.UIThread.RunJobs();
            // The first Enter may only close the list of suggestions, as it always has.
            for (var i = 0; i < 2 && vm.EnterRows.Count == 0; i++)
            {
                window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Single(vm.EnterRows);
            Assert.True(window.IsVisible);
        }
        finally { window.Close(); }
    }
}
