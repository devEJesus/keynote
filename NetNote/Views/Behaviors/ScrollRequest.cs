using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Lets a ViewModel scroll an item into view by its index (works with virtualization: the item doesn't need
/// to have a control yet). Usage: <c>behaviors:ScrollRequest.Index="{Binding ScrollRequest, Mode=TwoWay}"</c>.
/// </summary>
public static class ScrollRequest
{
    public static readonly AttachedProperty<int?> IndexProperty =
        AvaloniaProperty.RegisterAttached<ItemsControl, int?>("Index", typeof(ScrollRequest));

    public static int? GetIndex(ItemsControl items) => items.GetValue(IndexProperty);
    public static void SetIndex(ItemsControl items, int? value) => items.SetValue(IndexProperty, value);

    static ScrollRequest()
    {
        IndexProperty.Changed.AddClassHandler<ItemsControl>((items, _) =>
        {
            if (GetIndex(items) is not { } index)
                return;

            // After layout: a toggle that was just expanded needs its blocks measured first
            Dispatcher.UIThread.Post(() =>
            {
                if (index >= 0 && index < items.ItemCount)
                    items.ScrollIntoView(index);
                SetIndex(items, null);
            }, DispatcherPriority.Background);
        });
    }
}
