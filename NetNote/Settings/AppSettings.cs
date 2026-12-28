using System.Text.Json.Serialization;

namespace NetNote.Settings;

public enum AppTheme
{
    System, // follow Windows' light/dark setting
    Light,
    Dark
}

/// <summary>A set of surface and text colours (each with a light and a dark version).</summary>
public enum ThemePreset { Default, Paper, Nord, HighContrast }

/// <summary>The one colour that marks what's active: selection, checkboxes, links, buttons.</summary>
public enum AccentColor { Indigo, Blue, Green, Rose, Amber, Slate }

public enum EditorFont { Sans, Serif, Mono }

/// <summary>How wide the page's text column is.</summary>
public enum PageWidth { Narrow, Normal, Wide, Full }

/// <summary>What the app shows when it starts.</summary>
public enum StartView { LastPage, Today, Projects }

public enum BackupFrequency { Daily, Weekly, Off }

/// <summary>
/// How the window is drawn. Light: by the processor: far less memory (the graphics card's drivers are not loaded), starts sooner.
/// Smooth: by the graphics card (ANGLE): a little smoother on very large or high-resolution screens. Needs a restart.
/// </summary>
public enum GraphicsMode { Light, Smooth }

/// <summary>Per-device preferences, kept in settings.json (not in the database: they're not synced).</summary>
public sealed record AppSettings
{
    public AppTheme Theme { get; init; } = AppTheme.System;
    public ThemePreset Preset { get; init; } = ThemePreset.Default;
    public AccentColor Accent { get; init; } = AccentColor.Indigo;

    /// <summary>How much colour tags, callouts, highlights and covers have.</summary>
    public ContentStyle Content { get; init; } = ContentStyle.Calm;

    public EditorFont Font { get; init; } = EditorFont.Sans;

    /// <summary>The size of body text in pages, in points; headings scale with it.</summary>
    public double TextSize { get; init; } = DefaultTextSize;

    public PageWidth Width { get; init; } = PageWidth.Normal;

    public StartView StartWith { get; init; } = StartView.LastPage;

    public BackupFrequency Backups { get; init; } = BackupFrequency.Daily;

    /// <summary>Ctrl+Alt+Space anywhere opens a small box to jot a note into today's page (while NetNote is running).</summary>
    public bool QuickCapture { get; init; } = true;

    /// <summary>How the window is drawn; read when the app starts.</summary>
    public GraphicsMode Graphics { get; init; } = GraphicsMode.Light;

    /// <summary>Minutes without keys or mouse after which a running timer asks about the time away when you're back; 0 = never.</summary>
    public int IdleMinutes { get; init; } = 10;

    /// <summary>When the app was last seen with a timer running (written every minute then, and at close): a timer found running at the next start is compared with it.</summary>
    public DateTimeOffset? LastSeenAt { get; init; }

    /// <summary>How many automatic backups to keep (older ones are removed).</summary>
    public int BackupsToKeep { get; init; } = 7;

    /// <summary>Where the window was when the app was closed; null on the first start (the OS decides).</summary>
    public WindowPlacement? Window { get; init; }

    /// <summary>Sidebar width in pixels, as last dragged.</summary>
    public double SidebarWidth { get; init; } = 260;

    /// <summary>The page that was open when the app was closed; reopened at startup.</summary>
    public Guid? LastPageId { get; init; }

    public const double DefaultTextSize = 15;
    public const double MinTextSize = 13;
    public const double MaxTextSize = 20;
}

/// <summary>Size in device-independent pixels, position in screen pixels (as Avalonia reports them).</summary>
public sealed record WindowPlacement(int X, int Y, double Width, double Height, bool IsMaximized);

// Source-generated JSON: no reflection, so it works with NativeAOT. Enums are written by name ("Dark").
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
