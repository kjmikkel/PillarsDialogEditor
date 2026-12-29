using Avalonia.Automation;
using Avalonia.Controls;

namespace DialogEditor.Avalonia.Shared;

/// What saying yes costs. It decides the button's colour and what Enter does (GitHub issue 388).
public enum ConfirmKind
{
    /// An ordinary action, or a message with only an OK button. Enter confirms.
    Ordinary,
    /// Going ahead despite a risk: amber, and Enter cancels.
    Risky,
    /// Loses or undoes the user's work: red, and Enter cancels.
    LosesData,
}

public partial class ConfirmDialog : Window
{
    public ConfirmDialog() => InitializeComponent();   // XAML previewer

    /// All text arrives already localised; <paramref name="details"/> (e.g. file names) is
    /// shown in a scrolling list when non-empty. With <paramref name="showCancel"/> false it is a
    /// one-button message (GitHub issue 62: "newer file format"); the button then also answers Esc.
    public ConfirmDialog(string title, string message, string confirmText, ConfirmKind kind, IReadOnlyList<string>? details,
                         bool showCancel = true)
        : this()
    {
        Title                   = title;
        MessageText.Text        = message;
        ConfirmButton.Content   = confirmText;
        AutomationProperties.SetName(ConfirmButton, confirmText);
        ConfirmButton.Classes.Add(kind switch
        {
            ConfirmKind.Risky     => "caution",
            ConfirmKind.LosesData => "destructive",
            _                     => "primary",
        });
        (kind == ConfirmKind.Ordinary ? ConfirmButton : CancelButton).IsDefault = true;
        if (details is { Count: > 0 })
        {
            DetailsList.ItemsSource = details;
            DetailsBorder.IsVisible = true;
        }
        if (!showCancel)
        {
            CancelButton.IsVisible = false;
            ConfirmButton.IsCancel = true;
        }
        ConfirmButton.Click += (_, _) => Close(true);
        CancelButton.Click  += (_, _) => Close(false);
    }

    /// Modal over <paramref name="owner"/>; true when the user confirmed.
    public async Task<bool> ShowAsync(Window owner) => await ShowDialog<bool>(owner);
}
