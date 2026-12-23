using Avalonia;
using Avalonia.Headless;
using Avalonia.Themes.Fluent2;
using NetNote.UiTests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

namespace NetNote.UiTests;

/// <summary>
/// The application the UI tests run in: the app's theme, but none of its startup (no real database,
/// no settings file). Each test builds its own window over a temp database (see <see cref="AppUnderTest"/>).
/// </summary>
public sealed class TestApp : Application
{
    public override void Initialize() => Styles.Add(new Fluent2Theme());

    // Skia (real text layout, so caret lines and wrapping behave like in the app) without a real window
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
