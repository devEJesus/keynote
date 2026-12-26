using Avalonia;
using Avalonia.Headless;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Markup.Xaml.Styling;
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
    public override void Initialize()
    {
        // The same theme as the app (App.axaml): Fluent, NetNote's palette and styles
        Styles.Add(new Fluent2Theme());
        Styles.Add(new StyleInclude(new Uri("avares://NetNote/")) { Source = new Uri("avares://NetNote/Theme/Controls.axaml") });
        Resources.MergedDictionaries.Add(new ResourceInclude(new Uri("avares://NetNote/"))
        {
            Source = new Uri("avares://NetNote/Theme/Palette.axaml")
        });
    }

    // Skia (real text layout, so caret lines and wrapping behave like in the app) without a real window
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<TestApp>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
