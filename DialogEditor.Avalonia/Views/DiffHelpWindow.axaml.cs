using Avalonia.Controls;

namespace DialogEditor.Avalonia.Views;

public partial class DiffHelpWindow : Window
{
    public DiffHelpWindow()
    {
        InitializeComponent();
        CloseButton.Click += (_, _) => Close();
    }
}
