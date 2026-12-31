using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DialogEditor.Avalonia.Controls;
using DialogEditor.Avalonia.Input;
using DialogEditor.Avalonia.Shared.Theming;
using DialogEditor.Core.Editing;
using DialogEditor.Core.Layout;
using DialogEditor.Core.Models;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Services;
using System.Collections.Specialized;
using System.ComponentModel;

namespace DialogEditor.Avalonia.Views;

public partial class ConversationView : UserControl
{
    // Exposed so AnnotationView can divide drag deltas by zoom.
    internal double EditorZoom => Editor.ViewportZoom;

    private ConversationViewModel? _annotationVm;

    public ConversationView()
    {
        InitializeComponent();
        InitFontScaleZoom();

        // Issue 82 (spec §6): connections are drawn beneath the cards. NodifyAvalonia 6.6.0's editor
        // template puts the items presenter and PART_ConnectionsHost in one Canvas, both at ZIndex 0
        // with the connections declared second, so links drew across card text even with
        // DisplayConnectionsOnTop=False. A style can't reach the part, so lower it once the template
        // exists. CanvasCardRenderTests.Connection_PassingUnderACard_IsHiddenByIt samples the
        // rendered pixel and fails if a Nodify upgrade changes this.
        Editor.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<Control>("PART_ConnectionsHost") is { } connections)
                connections.ZIndex = -1;
        };

        Editor.AddHandler(ContextRequestedEvent, Editor_ContextRequested, RoutingStrategies.Tunnel);

        Editor.PropertyChanged += (_, e) =>
        {
            if (e.Property.Name is nameof(Editor.ViewportZoom) or nameof(Editor.ViewportLocation))
                SyncAllAnnotations();
        };

        // Sized from the viewport, not fixed (GitHub issue 264): a fixed 160×110 covered cards at
        // large text sizes. Set before the first layout too, so it never shows at a default size.
        Editor.SizeChanged += (_, e) => SizeMinimap(e.NewSize);
        SizeMinimap(default);

        DataContextChanged += (_, _) => { ResubscribeAnnotations(); FrameIfAlreadyLoaded(); };
        Loaded += (_, _) => { ResubscribeAnnotations(); SyncAllAnnotations(); };
    }

    private void SizeMinimap(global::Avalonia.Size viewport)
    {
        var size = MinimapSize(viewport);
        Minimap.Width  = size.Width;
        Minimap.Height = size.Height;
    }

    // A share of the canvas width, at the old 160×110 aspect, kept between legible and useful.
    // It follows the canvas, not the font: the cards it sketches grow with the font, and the
    // overview stays the same small part of the canvas.
    private const double MinimapShare     = 0.18;
    private const double MinimapMinWidth  = 120;
    private const double MinimapMaxWidth  = 240;
    private const double MinimapAspect    = 110.0 / 160.0;

    internal static global::Avalonia.Size MinimapSize(global::Avalonia.Size viewport)
    {
        var width = Math.Clamp(viewport.Width * MinimapShare, MinimapMinWidth, MinimapMaxWidth);
        return new global::Avalonia.Size(width, width * MinimapAspect);
    }

    private void ResubscribeAnnotations()
    {
        if (_annotationVm is not null)
        {
            _annotationVm.ConversationLoaded -= OnConversationLoaded;
            _annotationVm.Annotations.CollectionChanged -= OnAnnotationsChanged;
            _annotationVm.Connections.CollectionChanged -= OnConnectionsMoved;
            foreach (var ann in _annotationVm.Annotations)
                ann.PropertyChanged -= OnAnnotationWorldChanged;
        }

        _annotationVm = DataContext as ConversationViewModel;

        if (_annotationVm is not null)
        {
            _annotationVm.ConversationLoaded += OnConversationLoaded;
            _annotationVm.Annotations.CollectionChanged += OnAnnotationsChanged;
            _annotationVm.Connections.CollectionChanged += OnConnectionsMoved;
            foreach (var ann in _annotationVm.Annotations)
                ann.PropertyChanged += OnAnnotationWorldChanged;
        }

        SyncAllAnnotations();
    }

    private void OnAnnotationsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (AnnotationViewModel ann in e.OldItems)
                ann.PropertyChanged -= OnAnnotationWorldChanged;
        if (e.NewItems is not null)
            foreach (AnnotationViewModel ann in e.NewItems)
                ann.PropertyChanged += OnAnnotationWorldChanged;
        SyncAllAnnotations();
    }

    private void OnAnnotationWorldChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is AnnotationViewModel ann &&
            e.PropertyName is nameof(AnnotationViewModel.X) or nameof(AnnotationViewModel.Y)
                          or nameof(AnnotationViewModel.Width) or nameof(AnnotationViewModel.Height))
        {
            ann.SyncScreen(Editor.ViewportZoom, Editor.ViewportLocation.X, Editor.ViewportLocation.Y);
        }
    }

    private void SyncAllAnnotations()
    {
        if (DataContext is not ConversationViewModel vm) return;
        var zoom = Editor.ViewportZoom;
        var loc  = Editor.ViewportLocation;
        foreach (var ann in vm.Annotations)
            ann.SyncScreen(zoom, loc.X, loc.Y);
    }

    /// Raised when the user presses Enter on a selected node — MainWindow owns
    /// the detail panel and moves focus there (keyboard path into text editing).
    public event EventHandler? FocusDetailRequested;

    // Keyboard nudge steps (canvas units). Ctrl+arrow = fine, Ctrl+Shift+arrow = coarse.
    private const double NudgeStep      = 10;
    private const double NudgeStepLarge = 50;

    private void Editor_KeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not ConversationViewModel vm) return;
        // Reading mode (issue 234): same allow-list as the main window, so nudge and connect keys do
        // nothing even though the key reaches the canvas first. Read from the canvas's own VM: a
        // floated canvas has no MainWindow ancestor.
        if (vm.IsReadingMode && !ReadingModeShortcuts.IsAllowed(e.Key, e.KeyModifiers)) return;

        var ctrl  = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        var none  = e.KeyModifiers == KeyModifiers.None;
        var step  = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? NudgeStepLarge : NudgeStep;

        var handled = e.Key switch
        {
            Key.Right when ctrl => vm.NudgeSelected(step, 0),
            Key.Left  when ctrl => vm.NudgeSelected(-step, 0),
            Key.Up    when ctrl => vm.NudgeSelected(0, -step),
            Key.Down  when ctrl => vm.NudgeSelected(0, step),
            Key.L     when ctrl => vm.TryBeginConnect(),
            // Issue 361: step focus through the selected node's links (Ctrl+L above is connect mode).
            Key.L     when none => vm.TryFocusLink(forward: true),
            Key.L     when e.KeyModifiers == KeyModifiers.Shift => vm.TryFocusLink(forward: false),

            Key.Right when none => vm.TryNavigate(CanvasNavDirection.Child),
            Key.Left  when none => vm.TryNavigate(CanvasNavDirection.Parent),
            Key.Up    when none => vm.TryNavigate(CanvasNavDirection.PreviousSibling),
            Key.Down  when none => vm.TryNavigate(CanvasNavDirection.NextSibling),

            Key.PageDown when none => vm.TryCycle(forward: true),
            Key.PageUp   when none => vm.TryCycle(forward: false),
            Key.Home     when none => vm.TrySelectRoot(),

            // Order matters: connect-mode arms must win over the unconditional
            // SelectedNode-based arms below (same Key, both `when none`).
            Key.Enter when none && vm.IsChoosingStartNode => vm.TryConfirmStartNode(vm.SelectedNode),
            Key.Enter when none && vm.IsConnecting => vm.TryConfirmConnection(),
            Key.Enter when none && vm.SelectedNode is not null => RaiseFocusDetail(),

            Key.Escape when none && vm.IsChoosingStartNode => CancelChoosingStartNode(vm),
            Key.Escape when none && vm.IsConnecting => vm.CancelConnect(),
            Key.Escape when none && vm.FocusedLink is not null => vm.ClearFocusedLink(),
            Key.Escape when none                    => vm.Deselect(),

            _ => false,
        };

        if (!handled) return;
        FollowSelection(vm);
        e.Handled = true;
    }

    // The Menu key and Shift+F10 open a menu on key-UP, as Avalonia's own context-menu handling
    // does. Opened on key-down, the menu was closed again at once: ContextMenu.PopupKeyUp closes an
    // open menu when the context-menu key is released (issue 361; the node menu had the same bug).
    private void Editor_KeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Handled || DataContext is not ConversationViewModel vm) return;
        if (vm.IsReadingMode && !ReadingModeShortcuts.IsAllowed(e.Key, e.KeyModifiers)) return;
        var menuKey = e.Key == Key.Apps
            || (e.Key == Key.F10 && e.KeyModifiers == KeyModifiers.Shift);
        if (menuKey && OpenSelectedNodeContextMenu(vm)) e.Handled = true;
    }

    // Issue 172: in pick mode a click on a node confirms it as the start node. Selection
    // alone doesn't, so clicking the node that is already selected must still count.
    private void Node_Tapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is ConversationViewModel { IsChoosingStartNode: true } vm
            && (sender as Control)?.DataContext is NodeViewModel node)
            e.Handled = vm.TryConfirmStartNode(node);
    }

    // Issue 172: Esc leaves start-node pick mode without changing anything.
    private static bool CancelChoosingStartNode(ConversationViewModel vm)
    {
        vm.CancelChooseStartNodeCommand.Execute(null);
        return true;
    }

    private bool RaiseFocusDetail()
    {
        FocusDetailRequested?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool OpenSelectedNodeContextMenu(ConversationViewModel vm)
    {
        // Issue 361: with a link focused the Menu key opens the link's menu, not the node's. Checks
        // real focus, not just FocusedLink: clicking the same node again leaves the selection (and so
        // FocusedLink) unchanged while focus has moved back to the node.
        if (vm.FocusedLink is { } link && LinkControl(link) is { IsKeyboardFocusWithin: true } linkControl
            && linkControl.ContextMenu is { } linkMenu)
        {
            // At the link's label: the link control itself covers the whole box between its two nodes.
            var label = link.LinkPositionLabelPoint;
            OpenAt(linkMenu, linkControl, new Rect(label.X, label.Y, 1, 1));
            return true;
        }
        if (vm.SelectedNode is null) return false;

        // The ContextMenu lives on the nodify:Node inside the item template, not
        // on the ItemContainer itself — walk down from the realized container.
        var container = Editor.ContainerFromItem(vm.SelectedNode);
        var owner = container?.GetVisualDescendants()
            .OfType<Control>()
            .FirstOrDefault(c => c.ContextMenu is not null);
        if (owner?.ContextMenu is not { } menu) return false;

        OpenAt(menu, owner, new Rect(owner.Bounds.Size));
        return true;
    }

    /// Opens a menu just below <paramref name="area"/> of a canvas element. ContextMenu's own
    /// placement is the mouse pointer, which is right for a right-click but can be anywhere when the
    /// menu comes from the keyboard (GitHub issue 366). Put back on close, so a right-click still
    /// opens at the pointer.
    ///
    /// Placed relative to the canvas, not the element: Avalonia clips the area to its target's bounds,
    /// and a link is drawn outside its own (always above them for the label, and wherever its nodes
    /// have negative positions).
    private void OpenAt(ContextMenu menu, Control owner, Rect area)
    {
        if (owner.TransformToVisual(Editor) is { } toEditor)
        {
            menu.Placement       = PlacementMode.BottomEdgeAlignedLeft;
            menu.PlacementTarget = Editor;
            var at = area.TransformToAABB(toEditor);
            // An area wholly outside the canvas would be clipped to nothing: use the nearest edge.
            menu.PlacementRect   = new Rect(
                Math.Clamp(at.X, 0, Math.Max(0, Editor.Bounds.Width  - 1)),
                Math.Clamp(at.Y, 0, Math.Max(0, Editor.Bounds.Height - 1)),
                Math.Max(1, at.Width), Math.Max(1, at.Height));
        }
        menu.Closed += Reset;
        menu.Open(owner);

        void Reset(object? sender, RoutedEventArgs e)
        {
            menu.Closed -= Reset;
            menu.ClearValue(ContextMenu.PlacementProperty);
            menu.ClearValue(ContextMenu.PlacementTargetProperty);
            menu.ClearValue(ContextMenu.PlacementRectProperty);
        }
    }

    // Keep the selected node on screen after every keyboard move, and put focus on it so a
    // screen reader announces it (GitHub issue 242: focus on the bare editor said nothing).
    // With no selection, focus goes back to the editor, the canvas's Tab stop.
    private void FollowSelection(ConversationViewModel vm)
    {
        if (vm.SelectedNode is not { } node)
        {
            if (Editor.IsKeyboardFocusWithin) Editor.Focus();
            return;
        }
        // Issue 361: a focused link takes focus instead of its node; bring the node it points to
        // into view so the far end of the link is on screen too.
        var target = vm.FocusedLink is { } focused
            ? vm.Nodes.FirstOrDefault(n => n.Input == focused.Target) ?? node
            : node;
        Editor.BringIntoView(new global::Avalonia.Point(target.Location.X, target.Location.Y));
        if (!Editor.IsKeyboardFocusWithin) return;
        if (vm.FocusedLink is { } link && LinkControl(link) is { } linkControl)
            linkControl.Focus(NavigationMethod.Directional);
        else
            Editor.ContainerFromItem(node)?.Focus(NavigationMethod.Directional);
    }

    private CanvasConnection? LinkControl(ConnectionViewModel link) =>
        Editor.GetVisualDescendants().OfType<CanvasConnection>().FirstOrDefault(c => c.DataContext == link);

    // Moving a link (Move Earlier/Later) reorders Connections, so the ItemsControl may re-realize
    // its line and drop focus; put it back on the still-focused link (issue 361).
    private void OnConnectionsMoved(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action != NotifyCollectionChangedAction.Move || DataContext is not ConversationViewModel vm) return;
        if (vm.FocusedLink is null) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (vm.FocusedLink is { } link && Editor.IsKeyboardFocusWithin && LinkControl(link) is { } c && !c.IsFocused)
                c.Focus(NavigationMethod.Directional);
        });
    }

    private void Editor_GotFocus(object? sender, GotFocusEventArgs e)
    {
        // Only keyboard-driven focus (Tab) auto-restores a selection. Pointer
        // focus must not: clicking empty canvas is how mouse users deselect.
        if (e.NavigationMethod != NavigationMethod.Tab) return;
        if (DataContext is not ConversationViewModel vm) return;

        if (vm.EnsureKeyboardSelection())
            FollowSelection(vm);
    }

    public void FocusSearch()
    {
        SearchBox.Focus();
        SearchBox.SelectAll();
    }

    public void FocusEditor() => Editor.Focus();

    private void SearchBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is ConversationViewModel vm)
        {
            vm.SearchQuery = string.Empty;
            Editor.Focus();
            e.Handled = true;
        }
    }

    // ── Font scale magnifies the canvas (issue 82) ───────────────────────────────
    // The canvas's text, cards and gaps are fixed canvas units (Canvas.* tokens / CardMetrics)
    // that FontScaleApplier never touches. Font scale multiplies the zoom instead, so a card
    // shows exactly the same text at 2.0x as at 1.0x, and saved layouts stay valid at every
    // scale. The zoom range is scaled too, so the user's zoom range doesn't change.
    // The subscription lives between attach and detach (not constructor to detach): the docking
    // shell can re-host this view, and a constructor-only subscription would silently drop live
    // font-scale changes after a re-attach. Re-attaching re-applies the current scale to catch
    // any change that happened while detached.
    private double _baseMinZoom, _baseMaxZoom;
    private bool _fontScaleAttachedBefore;
    internal double FontScaleFactor { get; private set; } = 1.0;

    private void InitFontScaleZoom()
    {
        _baseMinZoom = Editor.MinViewportZoom;
        _baseMaxZoom = Editor.MaxViewportZoom;
        AttachedToVisualTree += (_, _) =>
        {
            ApplyFontScale(FontScaleService.Current.Scale, keepUserZoom: _fontScaleAttachedBefore);
            _fontScaleAttachedBefore = true;
            FontScaleService.Current.PropertyChanged -= OnFontScaleChanged; // idempotent
            FontScaleService.Current.PropertyChanged += OnFontScaleChanged;
        };
        DetachedFromVisualTree += (_, _) => FontScaleService.Current.PropertyChanged -= OnFontScaleChanged;
    }

    private void OnFontScaleChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FontScaleService.Scale))
            ApplyFontScale(FontScaleService.Current.Scale, keepUserZoom: true);
    }

    private void ApplyFontScale(double scale, bool keepUserZoom)
    {
        if (scale <= 0) return;
        var userZoom = keepUserZoom ? Editor.ViewportZoom / FontScaleFactor : 1.0;
        // Keep the viewport centre in place while the zoom changes.
        var centre = Editor.ViewportLocation + new global::Avalonia.Vector(
            Editor.ViewportSize.Width / 2, Editor.ViewportSize.Height / 2);
        FontScaleFactor = scale;
        // Widen the range before zooming, so the new zoom is never clamped by the old limits.
        Editor.MinViewportZoom = Math.Min(_baseMinZoom * scale, Editor.MinViewportZoom);
        Editor.MaxViewportZoom = Math.Max(_baseMaxZoom * scale, Editor.MaxViewportZoom);
        Editor.ViewportZoom    = userZoom * scale;
        Editor.MinViewportZoom = _baseMinZoom * scale;
        Editor.MaxViewportZoom = _baseMaxZoom * scale;
        Editor.ViewportLocation = centre - new global::Avalonia.Vector(
            Editor.ViewportSize.Width / 2, Editor.ViewportSize.Height / 2);
    }

    // Issue 82: plain FitToScreen fits content to the whole viewport, so the bottom-right minimap
    // covered cards. Widening the fitted area on the right by the minimap's share of the viewport
    // width leaves a free strip there for it.
    internal void FitToScreenClearOfMinimap()
    {
        var extent = Editor.ItemsExtent;
        if (extent.Width <= 0 || Editor.Bounds.Width <= 0) { Editor.FitToScreen(); return; }
        var reserved = Minimap.IsVisible ? Minimap.Bounds.Width + Minimap.Margin.Left + Minimap.Margin.Right : 0;
        var usable = Math.Max(1, Editor.Bounds.Width - reserved);
        var widened = extent.Width * Editor.Bounds.Width / usable;
        Editor.FitToScreen(new Rect(extent.X, extent.Y, widened, extent.Height));
    }

    /// The lowest zoom (before font scale) a conversation opens at: a graph that only fits further
    /// out opens on its root instead (GitHub issue 246). It is the zoom where cards show their full
    /// text: at the earlier 0.6, even small conversations opened with one line per card (issue 82).
    internal const double MinOpeningZoom = CardDetail.CompactBelowZoom;

    // Screen pixels between the root card and the canvas's left edge when opening on the root.
    private const double OpeningRootMargin = 24;

    // The cards only have their sizes (and ItemsExtent its value) after the next layout pass,
    // so frame once that has run rather than straight away.
    private void OnConversationLoaded(object? sender, EventArgs e)
    {
        _framedConversation = (sender as ConversationViewModel)?.ConversationName;
        Dispatcher.UIThread.Post(FrameConversation, DispatcherPriority.Background);
    }

    private string? _framedConversation = "";   // a view model that has loaded nothing has no name

    // Compare Versions hands over a conversation that is already loaded, so its ConversationLoaded
    // fired before this view could hear it (GitHub issue 409). Compared by name, not by view model:
    // the applied preview rebuilds the same conversation on every tick, and the view must not jump.
    private void FrameIfAlreadyLoaded()
    {
        if (DataContext is ConversationViewModel { Nodes.Count: > 0 } vm && vm.ConversationName != _framedConversation)
            OnConversationLoaded(vm, EventArgs.Empty);
    }

    /// GitHub issue 246: open a conversation on the whole graph, clear of the minimap, when that
    /// fits at a readable zoom; otherwise on the root node at that zoom. The default view
    /// (origin at the top-left) cut off every card above y = 0, and showed nothing of a big graph.
    internal void FrameConversation()
    {
        if (DataContext is not ConversationViewModel vm || vm.Nodes.Count == 0) return;
        if (Editor.Bounds.Width <= 0 || Editor.Bounds.Height <= 0) return;

        FitToScreenClearOfMinimap();
        var minZoom = MinOpeningZoom * FontScaleFactor;
        if (Editor.ViewportZoom >= minZoom) return;

        var root = vm.Nodes.FirstOrDefault(n => n.NodeId == 0) ?? vm.Nodes[0];
        var rootHeight = CardMetrics.EstimateHeight(root.DefaultText);
        Editor.ViewportZoom = minZoom;
        var visibleHeight = Editor.Bounds.Height / minZoom;
        Editor.ViewportLocation = new global::Avalonia.Point(
            root.Location.X - OpeningRootMargin / minZoom,
            root.Location.Y + rootHeight / 2 - visibleHeight / 2);
    }

    private void FitToScreen_Click(object? sender, RoutedEventArgs e) => FitToScreenClearOfMinimap();
    private void ZoomIn_Click(object? sender, RoutedEventArgs e)      => Editor.ZoomIn();
    private void ZoomOut_Click(object? sender, RoutedEventArgs e)     => Editor.ZoomOut();

    public void ScrollToNode(NodeViewModel node)
    {
        node.IsSelected = true;
        Editor.BringIntoView(new global::Avalonia.Point(node.Location.X, node.Location.Y));
    }

    private void CenterOnRoot_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ConversationViewModel vm) return;
        var root = vm.Nodes.FirstOrDefault(n => n.NodeId == 0);
        if (root is not null)
            Editor.BringIntoView(new global::Avalonia.Point(root.Location.X, root.Location.Y));
    }

    // ── Annotation handlers ───────────────────────────────────────────────

    // Canvas coords captured on right-click (PointerPressed fires before the context menu
    // opens, so the position is still accurate when a MenuItem.Click eventually fires).
    private global::Avalonia.Point _contextMenuCanvasPos;

    private void Editor_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(Editor).Properties.IsRightButtonPressed) return;
        var screenPos = e.GetPosition(Editor);
        var zoom      = Editor.ViewportZoom;
        var origin    = Editor.ViewportLocation;
        var (cx, cy)  = CanvasMath.ScreenToCanvas(screenPos.X, screenPos.Y, zoom, origin.X, origin.Y);
        _contextMenuCanvasPos = new global::Avalonia.Point(cx, cy);
    }

    private void AddAnnotation_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ConversationViewModel vm) return;

        // Place at the centre of the current viewport.
        var zoom  = Editor.ViewportZoom;
        var loc   = Editor.ViewportLocation;
        var cx    = loc.X + (Editor.Bounds.Width  / 2) / zoom;
        var cy    = loc.Y + (Editor.Bounds.Height / 2) / zoom;

        var annotation = new AnnotationViewModel { X = cx - 120, Y = cy - 70 };
        vm.AddAnnotation(annotation);
    }

    private void CanvasMenu_AddNode_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ConversationViewModel vm) return;

        var newId   = vm.NextNodeId();
        var newNode = new NodeViewModel(
            new ConversationNode(newId, false, SpeakerCategory.Npc,
                string.Empty, string.Empty, [], [], [], "Conversation", "None"),
            new StringEntry(newId, string.Empty, string.Empty));

        vm.AddNode(newNode, new LayoutPoint((int)_contextMenuCanvasPos.X, (int)_contextMenuCanvasPos.Y));
    }

    private void CanvasMenu_AddAnnotation_Click(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not ConversationViewModel vm) return;

        var annotation = new AnnotationViewModel
        {
            X = _contextMenuCanvasPos.X - 120,
            Y = _contextMenuCanvasPos.Y - 70,
        };
        vm.AddAnnotation(annotation);
    }

    private void Annotation_DeleteRequested(object? sender, AnnotationViewModel annotation)
    {
        if (DataContext is ConversationViewModel vm)
            vm.DeleteAnnotation(annotation);
    }

    // Issue 234: the empty-space menu (add node, add note) is all edits, so reading mode shows none.
    // Tunnelled so it runs before the menu's own handler; a request from a node or a link is left to
    // that item's own menu (a node keeps "Show all lines by this speaker"). A link's menu holds only
    // Delete, which reading mode hides, so it would pop up empty: it is suppressed too.
    private void Editor_ContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not ConversationViewModel vm) return;
        if (!vm.IsReadingMode)
        {
            // Issue 366: a focused link holds its menu itself, so Avalonia opens it before the key
            // reaches Editor_KeyUp, at the middle of the box around the link. No pointer position
            // means the keyboard asked: open it on the link instead.
            if (e.Source is CanvasConnection && !e.TryGetPosition(null, out _))
                e.Handled = OpenSelectedNodeContextMenu(vm);
            return;
        }
        if (e.Source is global::Avalonia.Visual source
            && source.FindAncestorOfType<Nodify.ItemContainer>(includeSelf: true) is not null)
            return;
        e.Handled = true;
    }

    private void Editor_DoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is not ConversationViewModel vm) return;
        if (!vm.IsEditable) return;

        // Only create a node when tapping directly on the editor background
        if (e.Source is not Nodify.NodifyEditor) return;

        var screenPos  = e.GetPosition(Editor);
        var zoom       = Editor.ViewportZoom;
        var origin     = Editor.ViewportLocation;
        var (cx, cy)   = CanvasMath.ScreenToCanvas(screenPos.X, screenPos.Y, zoom, origin.X, origin.Y);
        var canvasPos  = new global::Avalonia.Point(cx, cy);

        var newId  = vm.NextNodeId();
        var newNode = new NodeViewModel(
            new ConversationNode(newId, false, SpeakerCategory.Npc,
                string.Empty, string.Empty, [], [], [], "Conversation", "None"),
            new StringEntry(newId, string.Empty, string.Empty));

        vm.AddNode(newNode, new LayoutPoint((int)canvasPos.X, (int)canvasPos.Y));
        e.Handled = true;
    }
}
