using Avalonia;
using System;
using System.IO;
using NetNote.Settings;
using Velopack;

namespace NetNote;

sealed class Program
{
    // Initialization code. Don't use any Avalonia, third-party APIs or any
    // SynchronizationContext-reliant code before AppMain is called: things aren't initialized
    // yet and stuff might break.
    [STAThread]
    public static void Main(string[] args)
    {
        // First thing: lets the installer and updates do their work (install, update, uninstall steps run
        // the app with special arguments and exit here). A normal start just continues.
        VelopackApp.Build().Run();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Avalonia configuration, don't remove; also used by visual designer.
    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new Win32PlatformOptions { RenderingMode = RenderingModes() })
#if DEBUG
            .WithDeveloperTools()
#endif
            .WithInterFont()
            .LogToTrace();

    // The window is drawn by the processor ("Light": about 100 MB less memory, a faster start) unless the setting says the graphics
    // card should do it. The settings file is read here, before Avalonia starts; a missing or broken file means the default
    private static Win32RenderingMode[] RenderingModes() =>
        new JsonSettingsStore(Path.Combine(AppFolder.Path, "settings.json")).Current.Graphics == GraphicsMode.Smooth
            ? [Win32RenderingMode.AngleEgl, Win32RenderingMode.Software]
            : [Win32RenderingMode.Software];
}