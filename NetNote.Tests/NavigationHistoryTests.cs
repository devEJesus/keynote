using NetNote.ViewModels;

namespace NetNote.Tests;

public class NavigationHistoryTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid(), C = Guid.NewGuid();

    [Fact]
    public void BackThenForward_ReturnsToThePagesInOrder()
    {
        var history = new NavigationHistory();
        history.Visit(A); // A -> B
        history.Visit(B); // B -> C (now on C)

        Assert.Equal(B, history.TakeBack());
        history.RememberForward(C); // now on B
        Assert.Equal(A, history.TakeBack());
        history.RememberForward(B); // now on A
        Assert.False(history.CanGoBack);

        Assert.Equal(B, history.TakeForward());
        history.RememberBack(A); // now on B
        Assert.Equal(C, history.TakeForward());
    }

    [Fact]
    public void VisitingAfterGoingBack_ClearsForward()
    {
        var history = new NavigationHistory();
        history.Visit(A);                       // on B
        Assert.Equal(A, history.TakeBack());
        history.RememberForward(B);             // on A, Forward -> B

        history.Visit(A);                       // open C from A

        Assert.False(history.CanGoForward);
        Assert.Equal(A, history.TakeBack());
    }

    [Fact]
    public void KeepsOnlyTheLast100Pages()
    {
        var history = new NavigationHistory();
        var pages = Enumerable.Range(0, 150).Select(_ => Guid.NewGuid()).ToList();
        foreach (var page in pages)
            history.Visit(page);

        var count = 0;
        while (history.TakeBack() is not null)
            count++;

        Assert.Equal(100, count);
    }
}
