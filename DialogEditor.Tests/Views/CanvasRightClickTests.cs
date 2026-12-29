using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DialogEditor.Avalonia.Views;
using DialogEditor.Tests.Helpers;
using DialogEditor.Tests.ViewModels;
using DialogEditor.ViewModels;
using DialogEditor.ViewModels.Resources;

namespace DialogEditor.Tests.Views;

/// Right-clicks on the whole canvas with real pointer input: opening a menu from code passes even when
/// a right-click can't reach it (that hid the dead link menu of issue 359).
public class CanvasRightClickTests
{
    private static (Window, ConversationView) Show()
    {
        Loc.Configure(new StubStringProvider());
        var vm = new ConversationViewModel(new StubDispatcher());
        vm.Nodes.Add(CanvasNavigationServiceTests.MakeNode(0, 100, 100));
        vm.Nodes.Add(CanvasNavigationServiceTests.MakeNode(1, 500, 100));
        var view = new ConversationView { DataContext = vm };
        var window = new Window { Content = view, Width = 1000, Height = 700 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, view);
    }

    private static void RightClick(Window window, Point at)
    {
        window.MouseMove(at);
        window.MouseDown(at, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        window.MouseUp(at, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void RightClickOnANode_OpensTheNodesMenu()
    {
        var (window, view) = Show();
        try
        {
            var node = view.GetVisualDescendants().OfType<Nodify.Node>().First();
            RightClick(window, node.TranslatePoint(new Point(node.Bounds.Width / 2, 12), window)!.Value);
            Assert.True(node.ContextMenu!.IsOpen);
        }
        finally { window.Close(); }
    }

    // The canvas still has to see the release, or it goes on panning with no button down.
    [AvaloniaFact]
    public void AfterTheNodesMenu_MovingThePointerDoesNotPanOrMoveTheNode()
    {
        var (window, view) = Show();
        try
        {
            var editor = view.FindControl<Nodify.NodifyEditor>("Editor")!;
            var node = view.GetVisualDescendants().OfType<Nodify.Node>().First();
            var at = node.TranslatePoint(new Point(node.Bounds.Width / 2, 12), window)!.Value;
            RightClick(window, at);
            node.ContextMenu!.Close();
            Dispatcher.UIThread.RunJobs();
            var (viewport, location) = (editor.ViewportLocation, ((NodeViewModel)node.DataContext!).Location);

            window.MouseMove(at + new Vector(80, 60));
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(viewport, editor.ViewportLocation);
            Assert.Equal(location, ((NodeViewModel)node.DataContext!).Location);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DraggingWithTheRightButton_FromANode_OpensNoMenu()
    {
        var (window, view) = Show();
        try
        {
            var node = view.GetVisualDescendants().OfType<Nodify.Node>().First();
            var at = node.TranslatePoint(new Point(node.Bounds.Width / 2, 12), window)!.Value;
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Right);
            for (var i = 1; i <= 5; i++) window.MouseMove(at + new Vector(30 * i, 20 * i), RawInputModifiers.RightMouseButton);
            window.MouseUp(at + new Vector(150, 100), MouseButton.Right);
            Dispatcher.UIThread.RunJobs();
            Assert.False(node.ContextMenu!.IsOpen);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void RightClickOnEmptyCanvas_OpensTheCanvasMenu()
    {
        var (window, view) = Show();
        try
        {
            var editor = view.FindControl<Nodify.NodifyEditor>("Editor")!;
            RightClick(window, editor.TranslatePoint(new Point(400, 400), window)!.Value);
            Assert.True(editor.ContextMenu!.IsOpen);
        }
        finally { window.Close(); }
    }
}
