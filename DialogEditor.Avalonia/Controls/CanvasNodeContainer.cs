using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Nodify;

namespace DialogEditor.Avalonia.Controls;

/// <summary>
/// A Nodify <see cref="ItemContainer"/> that exposes itself to UI Automation as a list item.
///
/// WHY THIS EXISTS (GitHub issue 311) — Nodify's <c>ItemContainer</c> overrides no
/// <c>OnCreateAutomationPeer</c>, so Avalonia gives it the default <c>NoneAutomationPeer</c>
/// and the node drops out of the UIA tree: its header text hangs straight off the canvas,
/// UIA hit-testing at a node returns the whole canvas, <c>GetClickablePoint()</c> fails and a
/// script or screen reader cannot select a node. With a peer the node is a named, selectable
/// <c>ListItem</c>. Created by <see cref="CanvasEditor"/>; delete both if Nodify ever ships a peer.
/// </summary>
public class CanvasNodeContainer : ItemContainer
{
    public CanvasNodeContainer(NodifyEditor editor) : base(editor) { }

    /// <summary>Use the stock ItemContainer theme (and our ItemContainerTheme based on it).</summary>
    protected override Type StyleKeyOverride => typeof(ItemContainer);

    protected override AutomationPeer OnCreateAutomationPeer() => new CanvasNodeAutomationPeer(this);

    private Point _rightPressedAt;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) _rightPressedAt = e.GetPosition(null);
    }

    /// <summary>
    /// Opens the node's menu on right-click (issue 395). Nodify's container captures the pointer on
    /// press, so the release never reaches the card that holds the menu, and like Nodify's connections
    /// (<see cref="CanvasConnection"/>) it skips the Avalonia base method that asks for one.
    /// </summary>
    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);   // selects the node, which the menu's commands act on

        if (e.Handled || e.InitialPressMouseButton != MouseButton.Right) return;
        // Dragging with the right button pans the canvas; only a click opens the menu.
        if (Point.Distance(e.GetPosition(null), _rightPressedAt) > NodifyEditor.HandleRightClickAfterPanningThreshold) return;

        // The release stays unhandled: the canvas has to see it too, to stop panning.
        this.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.ContextMenu is not null)
            ?.RaiseEvent(new ContextRequestedEventArgs(e));
    }
}

/// <summary>Selection-capable list-item peer for <see cref="CanvasNodeContainer"/>.</summary>
public class CanvasNodeAutomationPeer : ControlAutomationPeer, ISelectionItemProvider
{
    public CanvasNodeAutomationPeer(CanvasNodeContainer owner) : base(owner)
    {
        owner.PropertyChanged += (_, e) =>
        {
            if (e.Property == ItemContainer.IsSelectedProperty)
                RaisePropertyChangedEvent(
                    SelectionItemPatternIdentifiers.IsSelectedProperty,
                    e.OldValue, e.NewValue);
        };
    }

    private CanvasNodeContainer Container => (CanvasNodeContainer)Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;

    public bool IsSelected => Container.IsSelected;

    public ISelectionProvider? SelectionContainer =>
        Container.Editor is Control editor ? GetOrCreate(editor).GetProvider<ISelectionProvider>() : null;

    public void Select()
    {
        EnsureEnabled();
        Container.Editor?.UnselectAll();
        Container.IsSelected = true;
    }

    public void AddToSelection()
    {
        EnsureEnabled();
        Container.IsSelected = true;
    }

    public void RemoveFromSelection()
    {
        EnsureEnabled();
        Container.IsSelected = false;
    }
}
