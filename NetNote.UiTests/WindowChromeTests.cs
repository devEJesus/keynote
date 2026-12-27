using Avalonia.Controls.Chrome;
using Avalonia.Headless.XUnit;

namespace NetNote.UiTests;

public class WindowChromeTests
{
    [AvaloniaFact]
    public async Task TheWindowDrawsItsButtons_ButNotItsTitleOverOurLogo()
    {
        await using var app = await AppUnderTest.StartAsync();

        // The top-left corner is the app's own logo and name; the window's drawn title (its icon and "NetNote") would land on top of it
        var drawn = WindowDrawnDecorations.GetTitleBarDecorations(app.Window);
        Assert.Equal(TitleBarDecorations.None, drawn & TitleBarDecorations.Title);
        Assert.Equal(TitleBarDecorations.MinimizeButton | TitleBarDecorations.MaximizeButton | TitleBarDecorations.CloseButton,
            drawn & (TitleBarDecorations.MinimizeButton | TitleBarDecorations.MaximizeButton | TitleBarDecorations.CloseButton));
    }
}
