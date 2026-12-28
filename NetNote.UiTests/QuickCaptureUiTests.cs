using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Microsoft.Extensions.DependencyInjection;
using NetNote.Core.Enums;
using NetNote.Core.Models;
using NetNote.Settings;
using NetNote.ViewModels;
using NetNote.Views;
using Page = NetNote.Core.Models.Page;

namespace NetNote.UiTests;

public class QuickCaptureUiTests
{
    private static QuickCaptureCoordinator Coordinator(AppUnderTest app, bool enabled = true)
    {
        var coordinator = app.Services.GetRequiredService<QuickCaptureCoordinator>();
        coordinator.Attach(app.Window, enabled);
        return coordinator;
    }

    private static QuickCaptureWindow? Open(AppUnderTest app) =>
        app.Services.GetRequiredService<QuickCaptureCoordinator>().OpenWindow;

    [AvaloniaFact]
    public async Task EnablingIt_RegistersTheHotkey_AndSaysSo_DisablingItLetsGo()
    {
        await using var app = await AppUnderTest.StartAsync();

        var coordinator = Coordinator(app);
        Assert.True(app.Hotkey.IsRegistered);
        Assert.Contains("Ctrl+Alt+Space", coordinator.Status);

        coordinator.SetEnabled(false);
        Assert.False(app.Hotkey.IsRegistered);
        Assert.Equal("Off", coordinator.Status);

        coordinator.SetEnabled(true);
        Assert.True(app.Hotkey.IsRegistered);
    }

    [AvaloniaFact]
    public async Task WhenAnotherProgramHasTheCombination_TheStatusSaysSo()
    {
        await using var app = await AppUnderTest.StartAsync();
        app.Hotkey.CanRegister = false;

        var coordinator = Coordinator(app);

        Assert.False(app.Hotkey.IsRegistered);
        Assert.Contains("isn't available", coordinator.Status);
    }

    [AvaloniaFact]
    public async Task StartedDisabled_NeverRegisters()
    {
        await using var app = await AppUnderTest.StartAsync();

        var coordinator = Coordinator(app, enabled: false);

        Assert.Equal(0, app.Hotkey.Registrations);
        Assert.Equal("Off", coordinator.Status);
    }

    [AvaloniaFact]
    public async Task PressingTheHotkey_OpensTheBox_Enter_AddsTheNote_AndClosesIt()
    {
        await using var app = await AppUnderTest.StartAsync();
        var coordinator = Coordinator(app);
        Page? captured = null;
        coordinator.Captured += page => captured = page;

        app.Hotkey.Press();
        await app.WaitUntilAsync(() => Open(app) is not null);
        var window = Open(app)!;
        var model = (QuickCaptureViewModel)window.DataContext!;
        Assert.False(model.SaveCommand.CanExecute(null)); // nothing typed yet

        model.Text = "- [ ] phone the dentist";
        Assert.True(model.SaveCommand.CanExecute(null));
        await model.SaveCommand.ExecuteAsync(null);
        await app.WaitUntilAsync(() => Open(app) is null);

        Assert.NotNull(captured);
        var todo = Assert.Single(await app.Db.Blocks.GetByPageAsync(captured.Id));
        Assert.Equal((BlockType.Todo, "phone the dentist"), (todo.Type, todo.Content));
    }

    [AvaloniaFact]
    public async Task PressingItAgain_WhileTheBoxIsOpen_DoesNotOpenASecond()
    {
        await using var app = await AppUnderTest.StartAsync();
        Coordinator(app);

        app.Hotkey.Press();
        await app.WaitUntilAsync(() => Open(app) is not null);
        var first = Open(app);

        app.Hotkey.Press();
        await app.SettleAsync();

        Assert.Same(first, Open(app)); // the same box, brought to the front
        Open(app)!.Close();
    }

    [AvaloniaFact]
    public async Task Escape_ThrowsTheNoteAway_AddsNothing()
    {
        await using var app = await AppUnderTest.StartAsync();
        var coordinator = Coordinator(app);
        var captured = false;
        coordinator.Captured += _ => captured = true;

        app.Hotkey.Press();
        await app.WaitUntilAsync(() => Open(app) is not null);
        var window = Open(app)!;
        ((QuickCaptureViewModel)window.DataContext!).Text = "never mind";
        window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.None, null); // closes it: no release to send
        await app.WaitUntilAsync(() => Open(app) is null);

        Assert.False(captured);
        Assert.Empty(await app.Db.Pages.GetChildrenAsync(null)); // not even the Journal page
    }

    [AvaloniaFact]
    public async Task ABlankNote_CannotBeSaved()
    {
        await using var app = await AppUnderTest.StartAsync();
        var model = new QuickCaptureViewModel(app.Services.GetRequiredService<NetNote.Core.Services.QuickCaptureService>()) { Text = "   " };

        Assert.False(model.SaveCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task ANoteForThePageThatIsOpen_AppearsThereAtOnce()
    {
        await using var app = await AppUnderTest.StartAsync();
        var coordinator = Coordinator(app);
        coordinator.Captured += page => _ = app.Main.ShowCapturedNoteAsync(page);

        // Today's page is open
        var clock = app.Services.GetRequiredService<NetNote.Core.Abstractions.IClock>(); // "today" as the app sees it
        var today = await app.Db.Pages.GetOrCreateDailyNoteAsync(DateOnly.FromDateTime(clock.UtcNow.ToLocalTime().DateTime));
        await app.Main.Sidebar.ShowRestoredPageAsync(today.Id);
        await app.WaitUntilAsync(() => app.Main.Editor?.Page.Id == today.Id);

        app.Hotkey.Press();
        await app.WaitUntilAsync(() => Open(app) is not null);
        var model = (QuickCaptureViewModel)Open(app)!.DataContext!;
        model.Text = "an idea";
        await model.SaveCommand.ExecuteAsync(null);

        await app.WaitUntilAsync(() => app.Main.Editor!.Blocks.Any(b => b.Content == "an idea"));
    }

    [AvaloniaFact]
    public async Task TheSetting_DefaultsToOn_ShowsInSettings_AndTurnsTheHotkeyOffAndSavesIt()
    {
        await using var app = await AppUnderTest.StartAsync();
        var coordinator = Coordinator(app);
        await app.PressAsync(Key.OemComma, RawInputModifiers.Control);
        await app.WaitUntilAsync(() => app.Main.ShowsSettings);
        await app.SettleAsync();

        var settings = app.Main.Settings;
        Assert.True(settings.QuickCaptureOn);
        Assert.Contains(app.Window.GetVisualDescendantsOfType<TextBlock>(), t => t.Text == "Quick note from anywhere" && t.IsEffectivelyVisible);

        settings.QuickCaptureOn = false;

        Assert.False(app.Hotkey.IsRegistered);
        Assert.Equal("Off", settings.QuickCaptureStatus);
        var store = (ISettingsStore)app.Services.GetService(typeof(ISettingsStore))!;
        await app.WaitUntilAsync(() => !store.Current.QuickCapture);
        Assert.Equal(coordinator.Status, settings.QuickCaptureStatus);
    }
}

file static class VisualExtensions
{
    public static IEnumerable<T> GetVisualDescendantsOfType<T>(this Avalonia.Visual visual) where T : class =>
        Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(visual).OfType<T>();
}
