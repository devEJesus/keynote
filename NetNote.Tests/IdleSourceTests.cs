using NetNote.Settings;

namespace NetNote.Tests;

public class IdleSourceTests
{
    [Fact]
    public void Windows_AnswersWithATimeSinceTheLastInput()
    {
        if (!OperatingSystem.IsWindows())
            return; // only Windows has this call

        var idle = new WindowsIdleSource().GetIdleTime();

        Assert.NotNull(idle);
        Assert.InRange(idle.Value, TimeSpan.Zero, TimeSpan.FromDays(25)); // an hour, a day: sane; never negative or wrapped
    }

    [Fact]
    public void OtherSystems_CantTell() => Assert.Null(new NoIdleSource().GetIdleTime());
}
