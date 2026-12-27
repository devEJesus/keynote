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

    [Fact]
    public void Share_NoColumns_NoWidths() => Assert.Empty(WeightedRowPanel.Share(300, [], []));
}
