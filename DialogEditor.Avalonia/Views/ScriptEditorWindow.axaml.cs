using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Input;
using DialogEditor.ViewModels;

namespace DialogEditor.Avalonia.Views;

public partial class ScriptEditorWindow : Window
{
    public ScriptEditorWindow()
    {
        InitializeComponent();
        HintBar.AttachTo(this);
    }

    public ScriptEditorWindow(ScriptEditorViewModel vm) : this()
    {
        DataContext = vm;
        vm.Confirmed += Close;
        vm.Cancelled += Close;
    }

    // Enter presses OK (issue 388), but in a box that adds a script it adds what was typed: closing the
    // window would drop it. An Enter that picks from the list is handled by the box and never gets here.
    private void AddBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not AutoCompleteBox { Tag: ICommand add } box
            || string.IsNullOrWhiteSpace(box.Text)) return;
        add.Execute(null);
        e.Handled = true;
    }
}
