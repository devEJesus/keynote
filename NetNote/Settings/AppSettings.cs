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
}

// Source-generated JSON: no reflection, so it works with NativeAOT. Enums are written by name ("Dark").
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
