using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace NetNote.Views.Behaviors;

/// <summary>
/// Keeps a table's header row in view: when the table is scrolled up past the top of the page, the row slides down with the
/// scrolling, so the column names stay visible, and it never leaves its table. Nothing about the layout changes (the row is only
/// drawn lower), so the rows below don't jump.
/// Usage: <c>behaviors:StickyRow.IsSticky="{Binding IsHeader}"</c> on the row (inside a Border with the class "table").
/// </summary>
public static class StickyRow
{
    public static readonly AttachedProperty<bool> IsStickyProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("IsSticky", typeof(StickyRow));

    public static bool GetIsSticky(Control control) => control.GetValue(IsStickyProperty);
    public static void SetIsSticky(Control control, bool value) => control.SetValue(IsStickyProperty, value);

    // What each sticky row is currently attached to (to detach when it goes away)
    private static readonly AttachedProperty<EventHandler<ScrollChangedEventArgs>?> HandlerProperty =
        AvaloniaProperty.RegisterAttached<Control, EventHandler<ScrollChangedEventArgs>?>("Handler", typeof(StickyRow));

    private static readonly AttachedProperty<ScrollViewer?> ScrollProperty =
        AvaloniaProperty.RegisterAttached<Control, ScrollViewer?>("Scroll", typeof(StickyRow));

    static StickyRow()
    {
        IsStickyProperty.Changed.AddClassHandler<Control>((row, e) =>
        {
            row.AttachedToVisualTree -= OnAttached;
            row.DetachedFromVisualTree -= OnDetached;
            if (e.NewValue is true)
            {
                row.AttachedToVisualTree += OnAttached;
                row.DetachedFromVisualTree += OnDetached;
                if (row.IsAttachedToVisualTree())
                    Attach(row);
            }
            else
            {
                Detach(row);
            }
        });
    }

    private static void OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control row)
            Attach(row);
    }

    private static void OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (sender is Control row)
            Detach(row);
    }

    private static void Attach(Control row)
    {
        Detach(row);
        // The page's scroller: the nearest one that scrolls up and down (a wide table has a sideways one of its own)
        var scroll = row.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault(s => s.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled);
        if (scroll is null)
            return;

        EventHandler<ScrollChangedEventArgs> handler = (_, _) => Update(row, scroll);
        scroll.ScrollChanged += handler;
        row.SetValue(HandlerProperty, handler);
        row.SetValue(ScrollProperty, scroll);
        Update(row, scroll);
    }

    private static void Detach(Control row)
    {
        if (row.GetValue(ScrollProperty) is { } scroll && row.GetValue(HandlerProperty) is { } handler)
            scroll.ScrollChanged -= handler;
        row.SetValue(HandlerProperty, null);
        row.SetValue(ScrollProperty, null);
        Move(row, 0);
    }

    // The row's container (what the items panel positions) is what moves: it also has to draw over the rows below
    private static Control Container(Control row) => row.GetVisualParent() as Control ?? row;

    private static void Update(Control row, ScrollViewer scroll)
    {
        var container = Container(row);
        var table = row.FindAncestorOfType<Border>(); // the nearest Border: the table's frame, or the row's own
        while (table is not null && !table.Classes.Contains("table"))
            table = table.FindAncestorOfType<Border>();
        if (table is null)
            return;

        var current = (container.RenderTransform as TranslateTransform)?.Y ?? 0;

        // Where the row would be without the shift, and where its table ends, both in the page's viewport
        if (container.TranslatePoint(new Point(0, 0), scroll) is not { } top || table.TranslatePoint(new Point(0, table.Bounds.Height), scroll) is not { } bottom)
            return;

        var natural = top.Y - current;
        var room = bottom.Y - natural - container.Bounds.Height; // how far the row can go before it would leave the table
        var shift = Math.Clamp(-natural, 0, Math.Max(0, room));
        if (Math.Abs(shift - current) > 0.5)
            Move(row, shift);
    }

    private static void Move(Control row, double shift)
    {
        var container = Container(row);
        container.RenderTransform = shift == 0 ? null : new TranslateTransform(0, shift);
        container.ZIndex = shift == 0 ? 0 : 10; // over the rows it slides across

        // Opaque while it covers rows (the header's own tint is not enough)
        if (container is not ContentPresenter presenter)
            return;
        if (shift == 0)
            presenter.ClearValue(ContentPresenter.BackgroundProperty);
        else
            presenter.Background = presenter.TryFindResource("PageBackgroundBrush", presenter.ActualThemeVariant, out var page) ? page as IBrush : null;
    }
}
