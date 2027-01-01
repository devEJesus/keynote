using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.VisualTree;

namespace NetNote.Views.Controls;

/// <summary>
/// A vertical virtualizing panel for rows of different heights (the blocks of a page), built so that
/// typing never moves the page or takes the row away.
/// <para>
/// Avalonia's VirtualizingStackPanel places rows it hasn't measured using the <i>average</i> height of the
/// rows on screen. Far down a long page that average times the row number decides what's on screen, so
/// one row growing by a line (typing) shifts the guess by hundreds of pixels: the panel rebuilds every row,
/// the page jumps, and the focused TextBox is gone.
/// </para>
/// <para>
/// This panel remembers the height each item had when it was last measured (by item, so it follows the
/// item when blocks move) and uses a fixed estimate only for items never measured. Positions are the sum of
/// the heights above, which is cheap even for thousands of items. Rows are created for what's on screen
/// plus a buffer, reused when they scroll away, and the row with the keyboard focus is never taken away.
/// </para>
/// </summary>
public sealed class MeasuredStackPanel : VirtualizingPanel
{
    /// <summary>Height used for an item until it has been measured once (about one line of text).</summary>
    public static readonly StyledProperty<double> EstimatedRowHeightProperty =
        AvaloniaProperty.Register<MeasuredStackPanel, double>(nameof(EstimatedRowHeight), 34);

    public double EstimatedRowHeight
    {
        get => GetValue(EstimatedRowHeightProperty);
        set => SetValue(EstimatedRowHeightProperty, value);
    }

    /// <summary>
    /// Keeps the first item's row always created, wherever the page is scrolled: a table's header row stays in view while the rows
    /// below it scroll (see StickyRow), so it must exist even when its place is far above the screen.
    /// </summary>
    public static readonly StyledProperty<bool> PinFirstProperty =
        AvaloniaProperty.Register<MeasuredStackPanel, bool>(nameof(PinFirst));

    public bool PinFirst
    {
        get => GetValue(PinFirstProperty);
        set => SetValue(PinFirstProperty, value);
    }

    /// <summary>
    /// How much is created before the panel knows what part of it is on screen (the first layout): a screenful is plenty for a page; a
    /// table, which sits inside the page, needs less.
    /// </summary>
    public static readonly StyledProperty<double> FirstPassHeightProperty =
        AvaloniaProperty.Register<MeasuredStackPanel, double>(nameof(FirstPassHeight), 1200);

    public double FirstPassHeight
    {
        get => GetValue(FirstPassHeightProperty);
        set => SetValue(FirstPassHeightProperty, value);
    }

    static MeasuredStackPanel()
    {
        AffectsMeasure<MeasuredStackPanel>(EstimatedRowHeightProperty, PinFirstProperty, FirstPassHeightProperty);
    }

    private readonly Dictionary<object, double> _heights = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, Control> _realized = [];                    // index -> row
    private readonly Dictionary<object, Stack<Control>> _recyclePool = [];       // recycle key -> unused rows
    private readonly Dictionary<Control, object> _recycleKeys = [];

    private double[] _tops = [];    // top of each item, from the heights above it
    private Rect _viewport;         // the part of this panel that's on screen (and a buffer around it)
    private double _measuredWidth = double.NaN;
    private IScrollAnchorProvider? _anchorProvider;
    private int? _scrollIntoViewIndex;

    public MeasuredStackPanel()
    {
        EffectiveViewportChanged += (_, e) =>
        {
            // Only re-layout when the visible part really moved (not for sub-pixel noise)
            if (Math.Abs(e.EffectiveViewport.Top - _viewport.Top) > 1 || Math.Abs(e.EffectiveViewport.Height - _viewport.Height) > 1)
            {
                _viewport = e.EffectiveViewport;
                InvalidateMeasure();
            }
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _anchorProvider = this.GetVisualAncestors().OfType<IScrollAnchorProvider>().FirstOrDefault();
    }

    // ---------- Layout ----------

    protected override Size MeasureOverride(Size availableSize)
    {
        var items = Items;
        var width = availableSize.Width;

        // Another width wraps text differently: every remembered height is outdated
        if (!double.IsNaN(_measuredWidth) && Math.Abs(width - _measuredWidth) > 0.5)
            _heights.Clear();
        _measuredWidth = width;

        ComputeTops(items);

        // What should have a row: the viewport plus half a screen above and below (so scrolling a little,
        // or arrow keys, find rows ready). Before the viewport is known, the first screenful.
        var buffer = Math.Max(_viewport.Height / 2, 300);
        var top = _viewport.Height > 0 ? _viewport.Top - buffer : 0;
        var bottom = _viewport.Height > 0 ? _viewport.Bottom + buffer : FirstPassHeight;
        var (first, last) = Range(items.Count, top, bottom);

        // Recycle rows that went out of range, except the one being typed in
        foreach (var (index, row) in _realized.ToList())
        {
            var keep = (index >= first && index <= last) || index == _scrollIntoViewIndex || row.IsKeyboardFocusWithin
                       || (PinFirst && index == 0);
            if (!keep)
                Recycle(index, row);
        }

        // Create and measure the rows one at a time from the top of the range, and stop when they fill it. The tops of items never
        // measured are only estimates: a table block is a thousand pixels, not the 34 the estimate says, and creating every row that
        // an estimate calls "on screen" would create far too many (all of them, for a page of big tables) before any is measured
        var changed = false;
        for (var i = first; i < items.Count && _tops[i] <= bottom; i++)
        {
            Realize(i, items[i]);
            if (_realized.TryGetValue(i, out var created) && MeasureRow(i, created, items, width))
            {
                changed = true;
                ComputeTops(items); // the rows below it move: whether the next one is still on screen depends on it
            }
        }

        if (PinFirst && items.Count > 0)
            Realize(0, items[0]);
        if (_scrollIntoViewIndex is { } target && target < items.Count)
            Realize(target, items[target]);

        // The rows not measured yet (the pinned one, the one being typed in, the scroll target); heights that changed move the rows below
        foreach (var (index, row) in _realized)
        {
            if (MeasureRow(index, row, items, width))
                changed = true;
        }

        if (changed)
            ComputeTops(items);

        var total = items.Count == 0 ? 0 : _tops[^1] + HeightOf(items[^1]);
        var maxWidth = _realized.Values.Select(r => r.DesiredSize.Width).DefaultIfEmpty(0).Max();
        return new Size(double.IsInfinity(width) ? maxWidth : width, total);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var items = Items;
        foreach (var (index, row) in _realized)
            row.Arrange(new Rect(0, _tops[index], finalSize.Width, HeightOf(items[index])));

        // ScrollIntoView: now that the row has its place, scroll the page to it (after this layout pass:
        // scrolling changes the layout, which mustn't happen in the middle of one)
        if (_scrollIntoViewIndex is { } target && _realized.TryGetValue(target, out var targetRow))
        {
            _scrollIntoViewIndex = null;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => targetRow.BringIntoView());
        }

        return finalSize;
    }

    // Measures a row and remembers its height; true when the height is not what was remembered
    private bool MeasureRow(int index, Control row, IReadOnlyList<object?> items, double width)
    {
        row.Measure(new Size(width, double.PositiveInfinity));
        var height = row.DesiredSize.Height;
        if (items[index] is not { } item || (_heights.TryGetValue(item, out var old) && Math.Abs(old - height) <= 0.1))
            return false;

        _heights[item] = height;
        return true;
    }

    private void ComputeTops(IReadOnlyList<object?> items)
    {
        if (_tops.Length != items.Count)
            _tops = new double[items.Count];

        double y = 0;
        for (var i = 0; i < items.Count; i++)
        {
            _tops[i] = y;
            y += HeightOf(items[i]);
        }
    }

    private double HeightOf(object? item) =>
        item is not null && _heights.TryGetValue(item, out var height) ? height : EstimatedRowHeight;

    // The items overlapping [top, bottom): binary search on the tops
    private (int First, int Last) Range(int count, double top, double bottom)
    {
        if (count == 0)
            return (0, -1);

        var first = Math.Max(0, UpperBound(top) - 1);
        var last = Math.Min(count - 1, Math.Max(first, UpperBound(bottom) - 1));
        return (first, last);

        // The first index whose top is greater than y
        int UpperBound(double y)
        {
            int lo = 0, hi = count;
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (_tops[mid] <= y)
                    lo = mid + 1;
                else
                    hi = mid;
            }

            return lo;
        }
    }

    // ---------- Rows ----------

    private void Realize(int index, object? item)
    {
        if (_realized.ContainsKey(index) || ItemContainerGenerator is not { } generator)
            return;

        Control row;
        if (generator.NeedsContainer(item, index, out var key))
        {
            key ??= typeof(object);
            if (_recyclePool.TryGetValue(key, out var pool) && pool.Count > 0)
            {
                row = pool.Pop();
                row.IsVisible = true;
            }
            else
            {
                row = generator.CreateContainer(item, index, key);
                _recycleKeys[row] = key;
                AddInternalChild(row);
            }

            generator.PrepareItemContainer(row, item, index);
            _realized[index] = row;
            generator.ItemContainerPrepared(row, item, index);
        }
        else
        {
            row = (Control)item!; // the item is a control itself
            if (!Children.Contains(row))
                AddInternalChild(row);
            _realized[index] = row;
        }

        _anchorProvider?.RegisterAnchorCandidate(row);
    }

    private void Recycle(int index, Control row)
    {
        _realized.Remove(index);
        _anchorProvider?.UnregisterAnchorCandidate(row);

        if (_recycleKeys.TryGetValue(row, out var key) && ItemContainerGenerator is { } generator)
        {
            generator.ClearItemContainer(row);
            row.IsVisible = false; // kept as a child: hiding is much cheaper than removing and adding again
            if (!_recyclePool.TryGetValue(key, out var pool))
                _recyclePool[key] = pool = new Stack<Control>();
            pool.Push(row);
        }
        else
        {
            RemoveInternalChild(row);
        }
    }

    // ---------- Item changes: shift indexes instead of rebuilding ----------

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(items, e);

        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                Shift(e.NewStartingIndex, e.NewItems!.Count);
                break;

            case NotifyCollectionChangedAction.Remove:
                Forget(e.OldItems!);
                RemoveRows(e.OldStartingIndex, e.OldItems!.Count);
                break;

            case NotifyCollectionChangedAction.Move:
                MoveRow(e.OldStartingIndex, e.NewStartingIndex);
                break;

            default: // Reset, Replace: start over (one rebuild, e.g. when a page is opened)
                // The heights are keyed by the items: leaving them would keep every block of every page ever shown in memory
                if (e.Action == NotifyCollectionChangedAction.Replace)
                    Forget(e.OldItems!);
                else
                    _heights.Clear();

                foreach (var (index, row) in _realized.ToList())
                    Recycle(index, row);
                break;
        }

        InvalidateMeasure();
    }

    private void Forget(System.Collections.IList removed)
    {
        foreach (var item in removed)
            _heights.Remove(item);
    }

    // Rows at or after `start` move down by `count` (negative: up)
    private void Shift(int start, int count)
    {
        var moved = _realized.Where(r => r.Key >= start).OrderBy(r => count > 0 ? -r.Key : r.Key).ToList();
        foreach (var (index, row) in moved)
        {
            _realized.Remove(index);
            _realized[index + count] = row;
            ItemContainerGenerator?.ItemContainerIndexChanged(row, index, index + count);
        }
    }

    private void RemoveRows(int start, int count)
    {
        for (var i = start; i < start + count; i++)
        {
            if (_realized.TryGetValue(i, out var row))
                Recycle(i, row);
        }

        Shift(start + count, -count);
    }

    // The same item at a new index: its row stays (focus and all), the rows in between shift by one
    private void MoveRow(int from, int to)
    {
        _realized.Remove(from, out var row);
        if (from < to)
        {
            for (var i = from + 1; i <= to; i++)
                MoveIndex(i, i - 1);
        }
        else
        {
            for (var i = from - 1; i >= to; i--)
                MoveIndex(i, i + 1);
        }

        if (row is not null)
        {
            _realized[to] = row;
            ItemContainerGenerator?.ItemContainerIndexChanged(row, from, to);
        }

        void MoveIndex(int oldIndex, int newIndex)
        {
            if (!_realized.Remove(oldIndex, out var shifted))
                return;
            _realized[newIndex] = shifted;
            ItemContainerGenerator?.ItemContainerIndexChanged(shifted, oldIndex, newIndex);
        }
    }

    // ---------- VirtualizingPanel ----------

    protected override Control? ScrollIntoView(int index)
    {
        if (index < 0 || index >= Items.Count)
            return null;

        // Realize the row in the next layout pass; ArrangeOverride then brings it into view
        _scrollIntoViewIndex = index;
        InvalidateMeasure();
        UpdateLayout();
        return _realized.GetValueOrDefault(index);
    }

    protected override Control? ContainerFromIndex(int index) => _realized.GetValueOrDefault(index);

    protected override int IndexFromContainer(Control container)
    {
        foreach (var (index, row) in _realized)
        {
            if (row == container)
                return index;
        }

        return -1;
    }

    protected override IEnumerable<Control>? GetRealizedContainers() => _realized.Values;

    // Moving between blocks with the keyboard is done by the editor itself
    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap) => null;
}
