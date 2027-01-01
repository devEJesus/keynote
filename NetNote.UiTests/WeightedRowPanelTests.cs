using Avalonia;
using Avalonia.Controls;
using NetNote.Views.Controls;

namespace NetNote.UiTests;

public class WeightedRowPanelTests
{
    [Fact]
    public void Share_ByWeight_WhenEveryoneFits()
    {
        var widths = WeightedRowPanel.Share(600, [2, 1, 1], [10, 10, 10]);
        Assert.Equal([300.0, 150.0, 150.0], widths);
    }

    [Fact]
    public void Share_NeverBelowAMinimum_TheRestIsSharedAgain()
    {
        // The second would get 100 by weight but needs 160: it takes 160 and the other two share the remaining 440 by weight
        var widths = WeightedRowPanel.Share(600, [3, 1, 2], [50, 160, 50]);
        Assert.Equal(160, widths[1], 6);
        Assert.Equal(600, widths.Sum(), 6);
        Assert.Equal(3.0 / 2.0, widths[0] / widths[2], 6);
    }

    [Fact]
    public void Share_WhenTheMinimumsDontFit_AllShrinkAlike()
    {
        var widths = WeightedRowPanel.Share(200, [1, 1], [150, 50]);
        Assert.Equal([150.0, 50.0], widths); // exactly the room there is
        var tight = WeightedRowPanel.Share(100, [1, 1], [150, 50]);
        Assert.Equal(75, tight[0], 6);
        Assert.Equal(25, tight[1], 6);
    }

    private static WeightedRowPanel RowOf(double[] mins)
    {
        var row = new WeightedRowPanel();
        foreach (var _ in mins)
            row.Children.Add(new Border());
        WeightedRowPanel.SetWeights(row, mins.Select(_ => 1.0).ToArray());
        WeightedRowPanel.SetMinWidths(row, mins);
        return row;
    }

    [Fact]
    public void ARow_IsNeverNarrowerThanItsColumnsNeed_SoAWideTableScrollsInsteadOfSqueezing()
    {
        var row = RowOf([150, 150, 150, 150]); // 600 needed
        row.Measure(new Size(400, 30));
        row.Arrange(new Rect(0, 0, 400, 30));

        Assert.Equal(600, row.ArrangedWidths.Sum(), 6);   // wider than the 400 it was offered: the scroller around it shows a bar
        Assert.All(row.ArrangedWidths, w => Assert.True(w >= 150 - 1e-9));
    }

    [Fact]
    public void ARow_WithRoomToSpare_FillsWhatItIsGiven()
    {
        var row = RowOf([100, 100]);
        row.Measure(new Size(800, 30));
        row.Arrange(new Rect(0, 0, 800, 30));

        Assert.Equal(800, row.ArrangedWidths.Sum(), 6);
    }

    [Fact]
    public void MeasuredWithoutALimit_ARowUsesTheWidthTheScrollerShows_OrItsMinimums()
    {
        var row = RowOf([100, 100]);
        WeightedRowPanel.SetAvailableWidth(row, 700);
        row.Measure(new Size(double.PositiveInfinity, 30));
        Assert.Equal(700, row.DesiredSize.Width, 6);

        var tight = RowOf([300, 300]);
        WeightedRowPanel.SetAvailableWidth(tight, 400);
        tight.Measure(new Size(double.PositiveInfinity, 30));
        Assert.Equal(600, tight.DesiredSize.Width, 6); // the minimums win
    }

    [Fact]
    public void Share_NoColumns_NoWidths() => Assert.Empty(WeightedRowPanel.Share(300, [], []));
}
