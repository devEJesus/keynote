using Avalonia;
using Avalonia.Controls;
using NetNote.Settings;

namespace NetNote.Views;

/// <summary>
/// Saves and restores the main window's size, position and sidebar width.
/// Pure view state (pixels, screens), so it lives with the views instead of in a ViewModel.
/// </summary>
internal static class WindowLayout
{
    // Same limits as the sidebar column in MainWindow.axaml
    private const double MinSidebarWidth = 180, MaxSidebarWidth = 480;

    /// <summary>Call before the window is shown.</summary>
    public static void Restore(MainWindow window, AppSettings settings)
    {
        window.RootGrid.ColumnDefinitions[0].Width =
            new GridLength(Math.Clamp(settings.SidebarWidth, MinSidebarWidth, MaxSidebarWidth));

        // Skip a saved position that's off every screen (e.g. a monitor was unplugged): let the OS place it
        if (settings.Window is not { } placement || !IsOnAScreen(window, placement))
            return;

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(placement.X, placement.Y);
        window.Width = Math.Max(placement.Width, window.MinWidth);
        window.Height = Math.Max(placement.Height, window.MinHeight);
        if (placement.IsMaximized)
            window.WindowState = WindowState.Maximized;
    }

    /// <summary>Call while closing, before the window is gone.</summary>
    public static AppSettings Capture(MainWindow window, AppSettings settings)
    {
        var placement = window.WindowState switch
        {
            WindowState.Normal => new WindowPlacement(
                window.Position.X, window.Position.Y, window.ClientSize.Width, window.ClientSize.Height, false),

            // Maximized: Avalonia doesn't report the size it would restore to, so keep the last normal one
            WindowState.Maximized => settings.Window is { } last
                ? last with { IsMaximized = true }
                : new WindowPlacement(window.Position.X, window.Position.Y, window.Width, window.Height, true),

            _ => settings.Window // minimized: keep what was saved before
        };

        return settings with
        {
            Window = placement,
            SidebarWidth = window.RootGrid.ColumnDefinitions[0].ActualWidth
        };
    }

    // The title bar's left part must be on a screen, so the window can still be grabbed and moved
    private static bool IsOnAScreen(Window window, WindowPlacement placement)
    {
        var titleBar = new PixelPoint(placement.X + 40, placement.Y + 10);
        return window.Screens.All.Any(screen => screen.WorkingArea.Contains(titleBar));
    }
}
