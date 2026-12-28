using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using NetNote.Settings;
using NetNote.ViewModels;

namespace NetNote.UiTests;

public class SettingsTests
{
    [AvaloniaFact]
    public async Task CtrlComma_OpensSettings_AChoiceIsAppliedAndSaved()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.PressAsync(Key.OemComma, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Main.ShowsSettings);
        await app.SettleAsync();
        Assert.Contains(app.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Accent colour" && t.IsEffectivelyVisible);

        var settings = app.Main.Settings;
        settings.SelectedAccent = settings.Accents.First(a => (AccentColor)a.Value == AccentColor.Green);
        settings.SelectedPreset = settings.Presets.First(p => (ThemePreset)p.Value == ThemePreset.Nord);
        settings.TextSize = 18;

        var theme = (FakeTheme)app.Services.GetService(typeof(IThemeService))!;
        Assert.Equal((AccentColor.Green, ThemePreset.Nord, 18.0), (theme.Applied!.Accent, theme.Applied.Preset, theme.Applied.TextSize));

        var store = (ISettingsStore)app.Services.GetService(typeof(ISettingsStore))!;
        await app.WaitUntilAsync(() => store.Current.Accent == AccentColor.Green && store.Current.TextSize == 18);
    }

    [AvaloniaFact]
    public async Task Graphics_DefaultsToLight_AndTheChoiceIsSaved_ForTheNextStart()
    {
        await using var app = await AppUnderTest.StartAsync();
        await app.PressAsync(Key.OemComma, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Main.ShowsSettings);
        await app.SettleAsync();

        var settings = app.Main.Settings;
        Assert.Equal(GraphicsMode.Light, (GraphicsMode)settings.SelectedGraphics.Value); // the lean way is the default
        Assert.Contains(app.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Graphics" && t.IsEffectivelyVisible);

        settings.SelectedGraphics = settings.GraphicsModes.First(g => (GraphicsMode)g.Value == GraphicsMode.Smooth);

        var store = (ISettingsStore)app.Services.GetService(typeof(ISettingsStore))!;
        await app.WaitUntilAsync(() => store.Current.Graphics == GraphicsMode.Smooth);
    }

    [Fact]
    public void ASettingsFileWithoutGraphics_MeansLight()
    {
        var path = Path.Combine(Path.GetTempPath(), $"netnote-settings-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """{ "Accent": "Green" }""");
            Assert.Equal(GraphicsMode.Light, new JsonSettingsStore(path).Current.Graphics);

            File.WriteAllText(path, """{ "Graphics": "Smooth" }""");
            Assert.Equal(GraphicsMode.Smooth, new JsonSettingsStore(path).Current.Graphics);

            File.WriteAllText(path, "{ not json");
            Assert.Equal(GraphicsMode.Light, new JsonSettingsStore(path).Current.Graphics);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [AvaloniaFact]
    public async Task ContentColour_CalmOrVivid_ChangesTheToneColours()
    {
        await using var app = await AppUnderTest.StartAsync();
        var service = new ThemeService();
        try
        {
            Color Fill(ContentStyle style)
            {
                service.Apply(new AppSettings { Theme = AppTheme.Light, Content = style });
                Assert.True(Application.Current!.TryGetResource("ToneBlueFill", ThemeVariant.Light, out var fill));
                return ((ISolidColorBrush)fill!).Color;
            }

            static int Spread(Color c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));

            var calm = Fill(ContentStyle.Calm);
            var vivid = Fill(ContentStyle.Vivid);
            Assert.NotEqual(calm, vivid);
            Assert.True(Spread(vivid) > Spread(calm));

            // The Settings page's switch is applied and saved with the others
            app.Main.Settings.SelectedContentStyle = app.Main.Settings.ContentStyles.First(c => (ContentStyle)c.Value == ContentStyle.Vivid);
            var theme = (FakeTheme)app.Services.GetService(typeof(IThemeService))!;
            Assert.Equal(ContentStyle.Vivid, theme.Applied!.Content);
        }
        finally
        {
            service.Apply(new AppSettings());
        }
    }

    [AvaloniaFact]
    public async Task ThemeService_RecoloursTheApp_AndSizesTheEditor()
    {
        await using var app = await AppUnderTest.StartAsync();
        var service = new ThemeService();
        try
        {
            service.Apply(new AppSettings { Accent = AccentColor.Rose, Theme = AppTheme.Light, TextSize = 18, Width = PageWidth.Wide });
            await app.SettleAsync();

            Assert.True(Application.Current!.TryGetResource("AccentBrush", ThemeVariant.Light, out var accent));
            Assert.Equal(Color.Parse("#E11D48"), ((ISolidColorBrush)accent!).Color);
            Assert.True(Application.Current.TryGetResource("EditorH1Size", null, out var h1));
            Assert.Equal(34.0, h1);
            Assert.True(Application.Current.TryGetResource("PageMaxWidth", null, out var width));
            Assert.Equal(980.0, width);
        }
        finally
        {
            service.Apply(new AppSettings()); // the defaults again, for the other tests
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
        }
    }

    [AvaloniaFact]
    public async Task StartWithProjects_ShowsTheProjectsView()
    {
        await using var app = await AppUnderTest.StartAsync();
        app.Main.StartWith = StartView.Projects;
        await app.Main.StartCommand.ExecuteAsync(null);
        Assert.True(app.Main.ShowsProjects);

        app.Main.StartWith = StartView.Today;
        await app.Main.StartCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => app.Main is { ShowsEditor: true, Editor: not null });
    }
}
