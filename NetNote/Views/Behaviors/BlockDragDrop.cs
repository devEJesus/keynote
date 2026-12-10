using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Reordering blocks by dragging their handle (an element with the "dragHandle" class).
/// Usage: <c>behaviors:BlockDragDrop.Handler="{Binding}"</c> on the blocks' ItemsControl.
/// While dragging, the block under the mouse gets the class "dropAbove" or "dropBelow" on its
/// container, which the view's styles turn into a line. Whether a drop is allowed is up to the handler.
/// </summary>
public static class BlockDragDrop
{
    public static readonly AttachedProperty<IBlockDropHandler?> HandlerProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, IBlockDropHandler?>("Handler", typeof(BlockDragDrop));

    public static IBlockDropHandler? GetHandler(ItemsControl items) => items.GetValue(HandlerProperty);
    public static void SetHandler(ItemsControl items, IBlockDropHandler? value) => items.SetValue(HandlerProperty, value);

    // The dragged block travels inside this app only, so it can be passed as the object itself
    private static readonly DataFormat<BlockViewModel> BlockFormat =
        DataFormat.CreateInProcessFormat<BlockViewModel>("netnote.block");

    private const double DragThreshold = 6; // a click on the handle is not a drag
    private const double ScrollZone = 40;   // dragging this close to the top/bottom edge scrolls the page
    private const double ScrollStep = 12;

    private static PointerPressedEventArgs? _pressedEvent;
    private static BlockViewModel? _pressedBlock;
    private static Point _pressedPoint;
    private static bool _dragging;
    private static Control? _markedContainer; // the block container currently showing the drop line

    static BlockDragDrop()
    {
        HandlerProperty.Changed.AddClassHandler<ItemsControl>((items, args) =>
        {
            if (args.OldValue is not null || args.NewValue is null)
                return;

            DragDrop.SetAllowDrop(items, true);
            items.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
            items.AddHandler(InputElement.PointerMovedEvent, OnPointerMoved, RoutingStrategies.Tunnel);
            items.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Reset(), RoutingStrategies.Tunnel);
            items.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            items.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Mark(null, below: false));
            items.AddHandler(DragDrop.DropEvent, OnDrop);
        });
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ItemsControl items || !e.GetCurrentPoint(items).Properties.IsLeftButtonPressed)
            return;

        // Only the handle starts a drag; pressing in the text selects text as usual
        if (HandleAt(e.Source)?.DataContext is not BlockViewModel block)
            return;

        _pressedBlock = block;
        _pressedEvent = e;
        _pressedPoint = e.GetPosition(items);
    }

    // async void: an event handler; it awaits the whole drag
    private static async void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (sender is not ItemsControl items || _pressedEvent is not { } pressed || _pressedBlock is not { } block || _dragging)
            return;

        var distance = e.GetPosition(items) - _pressedPoint;
        if (Math.Abs(distance.X) < DragThreshold && Math.Abs(distance.Y) < DragThreshold)
            return;

        _dragging = true;
        try
        {
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(BlockFormat, block));
            await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Move);
        }
        finally
        {
            Mark(null, below: false);
            Reset();
        }
    }

    private static void OnDragOver(object? sender, DragEventArgs e)
    {
        var items = (ItemsControl)sender!;
        AutoScroll(items, e);

        var target = DropTarget(items, e);
        e.DragEffects = target is null ? DragDropEffects.None : DragDropEffects.Move;
        Mark(target?.Container, target?.Below ?? false);
        e.Handled = true;
    }

    private static void OnDrop(object? sender, DragEventArgs e)
    {
        var items = (ItemsControl)sender!;
        if (DropTarget(items, e) is { } target)
            GetHandler(items)!.Drop(target.Dragged, target.InsertIndex);

        Mark(null, below: false);
        e.Handled = true;
    }

    private sealed record Target(BlockViewModel Dragged, int InsertIndex, Control Container, bool Below);

    // Which gap between blocks the mouse points at: the upper half of a block means "before it"
    private static Target? DropTarget(ItemsControl items, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetValue(BlockFormat) is not { } dragged
            || GetHandler(items) is not { } handler
            || ContainerAt(items, e.Source) is not { } container)
            return null;

        var index = items.IndexFromContainer(container);
        if (index < 0)
            return null;

        var below = e.GetPosition(container).Y > container.Bounds.Height / 2;
        var insertIndex = below ? index + 1 : index;
        return handler.CanDrop(dragged, insertIndex) ? new Target(dragged, insertIndex, container, below) : null;
    }

    // The nearest element marked as a drag handle, starting at the element that was pressed
    private static Control? HandleAt(object? source)
    {
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual is Control control && control.Classes.Contains("dragHandle"))
                return control;
        }

        return null;
    }

    // The item container (one per block) that holds the element under the mouse
    private static Control? ContainerAt(ItemsControl items, object? source)
    {
        var panel = items.ItemsPanelRoot;
        for (var visual = source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual.GetVisualParent() == panel)
                return visual as Control;
        }

        return null;
    }

    private static void Mark(Control? container, bool below)
    {
        if (_markedContainer is { } previous)
        {
            previous.Classes.Remove("dropAbove");
            previous.Classes.Remove("dropBelow");
        }

        _markedContainer = container;
        container?.Classes.Add(below ? "dropBelow" : "dropAbove");
    }

    // Avalonia doesn't scroll by itself during a drag: nudge the page when the mouse is near an edge
    private static void AutoScroll(ItemsControl items, DragEventArgs e)
    {
        if (items.FindAncestorOfType<ScrollViewer>() is not { } scroll)
            return;

        var y = e.GetPosition(scroll).Y;
        var step = y < ScrollZone ? -ScrollStep : y > scroll.Bounds.Height - ScrollZone ? ScrollStep : 0;
        if (step != 0)
            scroll.Offset = scroll.Offset.WithY(Math.Clamp(scroll.Offset.Y + step, 0, scroll.ScrollBarMaximum.Y));
    }

    private static void Reset()
    {
        _pressedEvent = null;
        _pressedBlock = null;
        _dragging = false;
    }
}
