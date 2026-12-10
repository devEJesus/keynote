using System.Text.Json.Serialization;

namespace NetNote.Settings;

public enum AppTheme
{
    System, // follow Windows' light/dark setting
    Light,
    Dark
}

/// <summary>Per-device preferences, kept in settings.json (not in the database: they're not synced).</summary>
public sealed record AppSettings
{
    public AppTheme Theme { get; init; } = AppTheme.System;

    /// <summary>Where the window was when the app was closed; null on the first start (the OS decides).</summary>
    public WindowPlacement? Window { get; init; }

    /// <summary>Sidebar width in pixels, as last dragged.</summary>
    public double SidebarWidth { get; init; } = 260;

    /// <summary>The page that was open when the app was closed; reopened at startup.</summary>
    public Guid? LastPageId { get; init; }
}

/// <summary>Size in device-independent pixels, position in screen pixels (as Avalonia reports them).</summary>
public sealed record WindowPlacement(int X, int Y, double Width, double Height, bool IsMaximized);

// Source-generated JSON: no reflection, so it works with NativeAOT. Enums are written by name ("Dark").
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
