using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NetNote.ViewModels;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Shift+click on a block selects the blocks from the current one to it.
/// Usage: <c>behaviors:ShiftClickSelect.Handler="{Binding}"</c> on the blocks' ItemsControl.
/// </summary>
public static class ShiftClickSelect
{
    public static readonly AttachedProperty<IBlockSelectionHandler?> HandlerProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, IBlockSelectionHandler?>("Handler", typeof(ShiftClickSelect));

    public static IBlockSelectionHandler? GetHandler(ItemsControl items) => items.GetValue(HandlerProperty);
    public static void SetHandler(ItemsControl items, IBlockSelectionHandler? value) => items.SetValue(HandlerProperty, value);

    static ShiftClickSelect()
    {
        HandlerProperty.Changed.AddClassHandler<ItemsControl>((items, args) =>
        {
            if (args.OldValue is null && args.NewValue is not null)
                items.AddHandler(InputElement.PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        });
    }

    private static void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not ItemsControl items || !e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            || !e.GetCurrentPoint(items).Properties.IsLeftButtonPressed)
            return;

        // The block whose row was clicked (its item container's DataContext)
        for (var visual = e.Source as Visual; visual is not null; visual = visual.GetVisualParent())
        {
            if (visual.GetVisualParent() == items.ItemsPanelRoot)
            {
                if ((visual as Control)?.DataContext is BlockViewModel block && GetHandler(items) is { } handler)
                {
                    handler.SelectTo(block);
                    e.Handled = true; // no caret placement or text selection
                }

                return;
            }
        }
    }
}
