using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Drag and drop of pages in the sidebar tree.
/// Usage: <c>behaviors:PageDragDrop.Handler="{Binding}"</c> on the TreeView (the sidebar ViewModel).
/// This class only follows the mouse and finds which page is under it; whether and how a drop
/// moves a page is decided by the handler.
/// </summary>
public static class PageDragDrop
{
    public static readonly AttachedProperty<IPageDropHandler?> HandlerProperty =
        AvaloniaProperty.RegisterAttached<TreeView, IPageDropHandler?>("Handler", typeof(PageDragDrop));

    public static IPageDropHandler? GetHandler(TreeView tree) => tree.GetValue(HandlerProperty);
    public static void SetHandler(TreeView tree, IPageDropHandler? value) => tree.SetValue(HandlerProperty, value);

    // The dragged node travels inside this app only, so it can be passed as the object itself
    private static readonly DataFormat<PageNodeViewModel> PageFormat =
        DataFormat.CreateInProcessFormat<PageNodeViewModel>("netnote.page");

    // A drag starts only after the mouse moved this far with the button down (a click is not a drag)
    private const double DragThreshold = 6;

    private static PointerPressedEventArgs? _pressedEvent;
    private static PageNodeViewModel? _pressedNode;
    private static Point _pressedPoint;
    private static bool _dragging;

    static PageDragDrop()
    {
        HandlerProperty.Changed.AddClassHandler<TreeView>((tree, args) =>
        {
            if (args.OldValue is not null || args.NewValue is null)
                return;

            DragDrop.SetAllowDrop(tree, true);
            tree.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            tree.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
            tree.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Reset(), RoutingStrategies.Tunnel);
            tree.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            tree.AddHandler(DragDrop.DropEvent, OnDrop);
        });
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not TreeView tree || !e.GetCurrentPoint(tree).Properties.IsLeftButtonPressed)
            return;

        // Pressing inside the rename box selects text; that's not a drag
        if ((e.Source as Visual)?.FindAncestorOfType<TextBox>(includeSelf: true) is not null)
            return;

        _pressedNode = NodeAt(e.Source);
        _pressedEvent = e;
        _pressedPoint = e.GetPosition(tree);
    }

    // async void: an event handler; it awaits the whole drag
    private static async void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not TreeView tree || _pressedEvent is not { } pressed || _pressedNode is not { } node || _dragging)
            return;

        var distance = e.GetPosition(tree) - _pressedPoint;
        if (Math.Abs(distance.X) < DragThreshold && Math.Abs(distance.Y) < DragThreshold)
            return;

        _dragging = true;
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(PageFormat, node));
            await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Move);
        }
        finally
        {
            Reset();
        }
    }

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = CanDrop(sender, e, out _, out _) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private static void OnDrop(object? sender, DragEventArgs e)
    {
        if (CanDrop(sender, e, out var dragged, out var target))
            GetHandler((TreeView)sender!)!.Drop(dragged!, target);
        e.Handled = true;
    }

    private static bool CanDrop(object? sender, DragEventArgs e, out PageNodeViewModel? dragged, out PageNodeViewModel? target)
    {
        dragged = e.DataTransfer.TryGetValue(PageFormat);
        target = NodeAt(e.Source); // null = empty area of the tree = top level
        return sender is TreeView tree
               && dragged is not null
               && GetHandler(tree) is { } handler
               && handler.CanDrop(dragged, target);
    }

    // The page whose row contains the given element (null if it isn't inside a row)
    private static PageNodeViewModel? NodeAt(object? source) =>
        (source as Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true)?.DataContext as PageNodeViewModel;

    private static void Reset()
    {
        _pressedEvent = null;
        _pressedNode = null;
        _dragging = false;
    }
}
