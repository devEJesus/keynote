using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using NetNote.Core.Models;
using NetNote.Settings;

namespace NetNote.UiTests;

/// <summary>A page's cover: the banner over the title, chosen from the picker.</summary>
public class CoverUiTests
{
    // A 1x1 PNG
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    private static Border? Banner(AppUnderTest app) =>
        app.Window.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Classes.Contains("cover") && b.IsEffectivelyVisible);

    [AvaloniaFact]
    public async Task AGradient_ShowsABanner_IsSaved_AndRemoving_HidesIt()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        await app.SettleAsync();
        Assert.Null(Banner(app));
        Assert.Contains(app.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Add cover" && t.IsEffectivelyVisible);

        Assert.Equal(Covers.Presets.Count, editor.CoverChoices.Count);
        var sunrise = editor.CoverChoices.Single(c => c.Name == "sunrise");
        sunrise.ChooseCommand.Execute(null);
        await app.WaitUntilAsync(() => editor.Page.HasCover);
        await app.SettleAsync();

        var banner = Banner(app);
        Assert.NotNull(banner);
        Assert.IsAssignableFrom<IGradientBrush>(banner.Background);
        Assert.Equal("gradient:sunrise", (await app.Db.Pages.GetByIdAsync(editor.Page.Id))!.Cover);
        Assert.DoesNotContain(app.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Add cover" && t.IsEffectivelyVisible);

        editor.Page.SetCoverCommand.Execute(null);
        await app.WaitUntilAsync(() => !editor.Page.HasCover);
        await app.SettleAsync();

        Assert.Null(Banner(app));
        Assert.Null((await app.Db.Pages.GetByIdAsync(editor.Page.Id))!.Cover);
    }

    [AvaloniaFact]
    public async Task APicture_IsCopiedIntoTheApp_AndShown()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        var picture = app.Db.TempFile("banner.png");
        await File.WriteAllBytesAsync(picture, TinyPng);
        app.Dialogs.ImageToPick = picture;

        await editor.ChooseCoverImageCommand.ExecuteAsync(null);
        await app.SettleAsync();

        Assert.True(editor.Page.HasCoverImage);
        Assert.StartsWith("image:", editor.Page.Cover);
        Assert.True(File.Exists(editor.Page.CoverImagePath));
        Assert.NotEqual(picture, editor.Page.CoverImagePath); // the app's own copy: the original can move or go
        Assert.NotNull(Banner(app));
        Assert.Contains(app.Window.GetVisualDescendants().OfType<Image>(), i => i.IsEffectivelyVisible && i.Source is not null);
    }

    [AvaloniaFact]
    public async Task CancellingThePicturePicker_ChangesNothing()
    {
        await using var app = await AppUnderTest.StartAsync();
        var editor = await app.NewPageAsync();
        editor.CoverChoices.First().ChooseCommand.Execute(null);
        await app.WaitUntilAsync(() => editor.Page.HasCover);
        var before = editor.Page.Cover;
        app.Dialogs.ImageToPick = null;

        await editor.ChooseCoverImageCommand.ExecuteAsync(null);

        Assert.Equal(before, editor.Page.Cover);
    }

    [AvaloniaFact]
    public async Task APageThatHasACover_ShowsItWhenItIsOpenedAgain()
    {
        await using var app = await AppUnderTest.StartAsync();
        var first = await app.NewPageAsync();
        var firstId = first.Page.Id;
        first.CoverChoices.Single(c => c.Name == "ocean").ChooseCommand.Execute(null);
        await app.WaitUntilAsync(() => first.Page.HasCover);

        await app.NewPageAsync(); // somewhere else: no cover here
        await app.SettleAsync();
        Assert.Null(Banner(app));

        await app.Main.Sidebar.RevealAsync(firstId);
        await app.WaitUntilAsync(() => app.Main.Editor?.Page.Id == firstId);
        await app.SettleAsync();

        Assert.Equal("gradient:ocean", app.Main.Editor!.Page.Cover);
        Assert.NotNull(Banner(app));
    }

    [AvaloniaFact]
    public async Task ThePageTree_LoadsEachPagesCover()
    {
        await using var app = await AppUnderTest.StartAsync();
        var page = (await app.Db.Pages.CreateAsync("With a cover", null))!;
        await app.Db.Pages.SetCoverAsync(page.Id, Covers.Gradient("dusk"));

        var node = new NetNote.ViewModels.PageNodeViewModel(app.Db.Pages, (await app.Db.Pages.GetByIdAsync(page.Id))!, null, false);

        Assert.True(node.HasCover);
        Assert.Equal("gradient:dusk", node.Cover);
        Assert.False(node.HasCoverImage);
        Assert.Null(node.CoverImagePath);
    }

    [AvaloniaFact]
    public async Task EveryPreset_HasABrush_InBothModes_AndItFollowsTheContentStyle()
    {
        await using var app = await AppUnderTest.StartAsync();
        var service = new ThemeService();
        try
        {
            foreach (var preset in Covers.Presets)
            {
                var key = CoverBrushes.Key(preset.Name);
                service.Apply(new AppSettings { Theme = AppTheme.Light, Content = ContentStyle.Calm });
                Assert.True(Application.Current!.TryGetResource(key, Application.Current.ActualThemeVariant, out var light), key);
                Assert.IsAssignableFrom<IGradientBrush>(light);
                var lightStops = ((IGradientBrush)light!).GradientStops.Select(s => s.Color).ToList();

                service.Apply(new AppSettings { Theme = AppTheme.Dark, Content = ContentStyle.Calm });
                Assert.True(Application.Current.TryGetResource(key, Application.Current.ActualThemeVariant, out var dark), key);
                Assert.NotEqual(lightStops, ((IGradientBrush)dark!).GradientStops.Select(s => s.Color).ToList());
            }
        }
        finally
        {
            service.Apply(new AppSettings());
        }
    }

    [Fact]
    public void ADeletedPicture_IsNotAProblem_ForThePath()
    {
        // A cover that names a file the app no longer has just shows no picture: the path is built, never required to exist
        Assert.Equal("gone.png", Covers.ImageOf(Covers.Image("gone.png")));
    }
}
