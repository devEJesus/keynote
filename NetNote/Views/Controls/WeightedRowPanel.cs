using Avalonia;
using Avalonia.Controls;

namespace NetNote.Views.Controls;

/// <summary>
/// Lays children out in one row, sharing the width by weight: a checkbox column gets a little, a title column a lot.
/// The weights come from <see cref="WeightsProperty"/>, which is inherited: set it once on the table and every row
/// (and the row of column letters) uses the same ones, so the columns line up. Without weights, or with the wrong
/// number of them, the width is shared equally. <see cref="MinWidthsProperty"/> says how narrow a column may get: a column
/// never goes below its minimum unless all of them together don't fit, and then they all shrink alike.
/// </summary>
public sealed class WeightedRowPanel : Panel
{
    public static readonly AttachedProperty<IReadOnlyList<double>?> WeightsProperty =
        AvaloniaProperty.RegisterAttached<WeightedRowPanel, Control, IReadOnlyList<double>?>("Weights", inherits: true);

    public static IReadOnlyList<double>? GetWeights(Control control) => control.GetValue(WeightsProperty);
    public static void SetWeights(Control control, IReadOnlyList<double>? value) => control.SetValue(WeightsProperty, value);

    public static readonly AttachedProperty<IReadOnlyList<double>?> MinWidthsProperty =
        AvaloniaProperty.RegisterAttached<WeightedRowPanel, Control, IReadOnlyList<double>?>("MinWidths", inherits: true);

    public static IReadOnlyList<double>? GetMinWidths(Control control) => control.GetValue(MinWidthsProperty);
    public static void SetMinWidths(Control control, IReadOnlyList<double>? value) => control.SetValue(MinWidthsProperty, value);

    static WeightedRowPanel()
    {
        AffectsMeasure<WeightedRowPanel>(WeightsProperty, MinWidthsProperty);
        AffectsArrange<WeightedRowPanel>(WeightsProperty, MinWidthsProperty);
    }

    /// <summary>The widths the columns were given the last time the row was arranged.</summary>
    public IReadOnlyList<double> ArrangedWidths { get; private set; } = [];

    private double[] Widths(double total)
    {
        var count = Children.Count;
        var weights = GetWeights(this) is { } w && w.Count == count ? w : Enumerable.Repeat(1.0, count).ToArray();
        var mins = GetMinWidths(this) is { } m && m.Count == count ? m : new double[count];
        return Share(total, weights, mins);
    }

    /// <summary>
    /// Shares <paramref name="total"/> by weight, but never gives a column less than its minimum: those take their minimum and the
    /// rest is shared again among the others. When the minimums alone are more than the total, they shrink in proportion.
    /// </summary>
    public static double[] Share(double total, IReadOnlyList<double> weights, IReadOnlyList<double> mins)
    {
        var count = weights.Count;
        var widths = new double[count];
        if (count == 0)
            return widths;

        if (mins.Sum() >= total)
            return mins.Select(m => total * (mins.Sum() > 0 ? m / mins.Sum() : 1.0 / count)).ToArray();

        var fixedAtMin = new bool[count];
        for (var round = 0; round <= count; round++)
        {
            var left = total - Enumerable.Range(0, count).Where(i => fixedAtMin[i]).Sum(i => mins[i]);
            var weightLeft = Enumerable.Range(0, count).Where(i => !fixedAtMin[i]).Sum(i => weights[i]);
            var changed = false;
            for (var i = 0; i < count; i++)
            {
                if (fixedAtMin[i])
                {
                    widths[i] = mins[i];
                    continue;
                }

                widths[i] = left * weights[i] / weightLeft;
                if (widths[i] < mins[i])
                {
                    fixedAtMin[i] = true;
                    changed = true;
                }
            }

            if (!changed)
                break;
        }

        return widths;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // With no width to share (measured to fit its content) use a width the content can wrap in
        var total = double.IsInfinity(availableSize.Width) ? 120.0 * Children.Count : availableSize.Width;
        var widths = Widths(total);
        var height = 0.0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(new Size(widths[i], availableSize.Height));
            height = Math.Max(height, Children[i].DesiredSize.Height);
        }

        return new Size(total, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var widths = Widths(finalSize.Width);
        ArrangedWidths = widths;
        var x = 0.0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Arrange(new Rect(x, 0, widths[i], finalSize.Height));
            x += widths[i];
        }

        return finalSize;
    }
}
