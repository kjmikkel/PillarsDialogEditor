using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;

namespace DialogEditor.Tests.Accessibility;

/// GitHub issue 385: a type-to-filter box or a number box puts focus on the text box in its
/// template, so that is what a screen reader announces. It had no name of its own, and F6 onto
/// Condition Search said only "edit".
public class InnerTextBoxNameTests
{
    public static TheoryData<Type> Kinds => new() { typeof(AutoCompleteBox), typeof(NumericUpDown) };

    [AvaloniaTheory]
    [MemberData(nameof(Kinds))]
    public void TheBoxThatTakesFocus_HasTheControlsNameAndHelp(Type kind)
    {
        var control = (Control)Activator.CreateInstance(kind)!;
        AutomationProperties.SetName(control, "Speaker");
        AutomationProperties.SetHelpText(control, "Who says the line.");
        var window = new Window { Content = control };
        window.Show();
        try
        {
            var peer = ControlAutomationPeer.CreatePeerForElement(control.GetVisualDescendants().OfType<TextBox>().Single());
            Assert.Equal("Speaker", peer.GetName());
            Assert.Equal("Who says the line.", peer.GetHelpText());
        }
        finally { window.Close(); }
    }
}
