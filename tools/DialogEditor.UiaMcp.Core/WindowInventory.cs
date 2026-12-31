namespace DialogEditor.UiaMcp.Core;

/// <summary>A top-level or owned window as UIA reports it, before any interpretation.</summary>
/// <param name="AcceptsInput">False while the OS has disabled the window (Win32 IsWindowEnabled),
/// which ShowDialog does to its owner.</param>
public record RawWindow(
    string Id,
    string Title,
    string AutomationId,
    string ClassName,
    nint Handle,
    bool AcceptsInput = true);

/// <summary>The seam between window enumeration and live UI Automation.</summary>
public interface IWindowSource
{
    IReadOnlyList<RawWindow> TopLevel();
    IReadOnlyList<RawWindow> OwnedBy(string id);
}

public sealed class WindowInventory(IWindowSource source, nint mainHandle)
{
    public IReadOnlyList<WindowInfo> Windows()
    {
        var result = new List<WindowInfo>();
        foreach (var top in source.TopLevel()) Walk(top, isModal: false, result);
        return result;
    }

    /// <summary>
    /// A window is modal when its owner takes no input. Avalonia's window peer can't say so:
    /// WindowPattern.IsModal is false even for a live ShowDialog window, and the owner's UIA
    /// IsEnabled stays true (measured 2026-09-06). But ShowDialog disables the owner's native
    /// window, and Show(owner) doesn't.
    ///
    /// Ownership alone used to be the signal, until issue 389 opened the tool windows with
    /// Show(this): every one of them then counted as modal and blocked the main window.
    ///
    /// While a real modal is open, a modeless window with the same owner is flagged too. That
    /// only allows acting on it, which is right: ShowDialog doesn't disable that window.
    /// </summary>
    private void Walk(RawWindow w, bool isModal, List<WindowInfo> into)
    {
        into.Add(new WindowInfo(w.Id, w.Title, w.AutomationId, w.ClassName,
            IsMain: w.Handle == mainHandle, IsModal: isModal, Handle: w.Handle));
        foreach (var owned in source.OwnedBy(w.Id)) Walk(owned, isModal: !w.AcceptsInput, into);
    }
}
