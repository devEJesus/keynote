using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NetNote.Core.Services;
using NetNote.Dialogs;
using NetNote.Settings;

namespace NetNote.ViewModels;

/// <summary>One option of a setting, as the settings page shows it (a pill, a colour swatch, a theme card).</summary>
public sealed record Choice(object Value, string Label, string? Detail = null)
{
    // Colours for swatches and theme previews; null when the option has none
    public IBrush? Swatch { get; init; }
    public IBrush? PreviewPage { get; init; }
    public IBrush? PreviewSidebar { get; init; }
    public IBrush? PreviewText { get; init; }
}

/// <summary>
/// The settings page: appearance (light/dark, theme, accent), the editor (font, text size, page width),
/// what opens at startup, and data (backups, export, import). Every change applies at once and is saved.
/// </summary>
public partial class SettingsViewModel : ViewModelBase
{
    private readonly ISettingsStore _settings;
    private readonly IThemeService _theme;
    private readonly ExportService _export;
    private readonly BackupService _backup;
    private readonly IDialogService _dialogs;
    private bool _loading;

    public IReadOnlyList<Choice> Themes { get; } =
    [
        new(AppTheme.System, "System"), new(AppTheme.Light, "Light"), new(AppTheme.Dark, "Dark")
    ];

    public IReadOnlyList<Choice> Presets { get; } = Enum.GetValues<ThemePreset>().Select(PresetChoice).ToList();

    public IReadOnlyList<Choice> Accents { get; } = Enum.GetValues<AccentColor>()
        .Select(a => new Choice(a, a.ToString()) { Swatch = new SolidColorBrush(Color.Parse(ThemePalette.AccentOf(a).Light)) })
        .ToList();

    public IReadOnlyList<Choice> ContentStyles { get; } =
    [
        new(ContentStyle.Calm, "Calm"), new(ContentStyle.Vivid, "Vivid")
    ];

    public IReadOnlyList<Choice> Fonts { get; } =
    [
        new(EditorFont.Sans, "Sans"), new(EditorFont.Serif, "Serif"), new(EditorFont.Mono, "Mono")
    ];

    public IReadOnlyList<Choice> Widths { get; } =
    [
        new(PageWidth.Narrow, "Narrow"), new(PageWidth.Normal, "Normal"), new(PageWidth.Wide, "Wide"), new(PageWidth.Full, "Full")
    ];

    public IReadOnlyList<Choice> StartViews { get; } =
    [
        new(StartView.LastPage, "Last page"), new(StartView.Today, "Today"), new(StartView.Projects, "Projects")
    ];

    /// <summary>How long without keys or mouse before a running timer asks about the time away (minutes; 0 = never).</summary>
    public IReadOnlyList<Choice> IdleChoices { get; } =
    [
        new(0, "Off"), new(5, "5 min"), new(10, "10 min"), new(20, "20 min"), new(30, "30 min")
    ];

    public IReadOnlyList<Choice> BackupFrequencies { get; } =
    [
        new(BackupFrequency.Daily, "Daily"), new(BackupFrequency.Weekly, "Weekly"), new(BackupFrequency.Off, "Off")
    ];

    public IReadOnlyList<Choice> GraphicsModes { get; } =
    [
        new(GraphicsMode.Light, "Light"), new(GraphicsMode.Smooth, "Smooth")
    ];

    [ObservableProperty] public partial Choice SelectedTheme { get; set; }
    [ObservableProperty] public partial Choice SelectedPreset { get; set; }
    [ObservableProperty] public partial Choice SelectedAccent { get; set; }
    [ObservableProperty] public partial Choice SelectedContentStyle { get; set; }
    [ObservableProperty] public partial Choice SelectedFont { get; set; }
    [ObservableProperty] public partial Choice SelectedWidth { get; set; }
    [ObservableProperty] public partial Choice SelectedStartView { get; set; }
    [ObservableProperty] public partial Choice SelectedBackupFrequency { get; set; }
    [ObservableProperty] public partial Choice SelectedIdle { get; set; }
    [ObservableProperty] public partial Choice SelectedGraphics { get; set; }

    private readonly IQuickCapture? _quickCapture;

    /// <summary>Ctrl+Alt+Space opens the quick note box from any program.</summary>
    [ObservableProperty] public partial bool QuickCaptureOn { get; set; } = true;

    /// <summary>The shortcut, or why it isn't working.</summary>
    [ObservableProperty] public partial string QuickCaptureStatus { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TextSizeLabel))]
    public partial double TextSize { get; set; }

    public string TextSizeLabel => $"{TextSize:0} pt";

    [ObservableProperty] public partial decimal BackupsToKeep { get; set; }

    /// <summary>"7 backups · latest today at 09:12".</summary>
    [ObservableProperty] public partial string BackupStatus { get; private set; } = "";

    /// <summary>The folder with the notes, their files and the backups.</summary>
    public string DataFolder => Path.GetDirectoryName(_backup.Folder) ?? _backup.Folder;

    public double MinTextSize => AppSettings.MinTextSize;
    public double MaxTextSize => AppSettings.MaxTextSize;

    public SettingsViewModel(
        ISettingsStore settings, IThemeService theme, ExportService export, BackupService backup, IDialogService dialogs,
        IQuickCapture? quickCapture = null)
    {
        _quickCapture = quickCapture;
        _settings = settings;
        _theme = theme;
        _export = export;
        _backup = backup;
        _dialogs = dialogs;
        Load(settings.Current);
    }

    private void Load(AppSettings s)
    {
        _loading = true;
        SelectedTheme = Find(Themes, s.Theme);
        SelectedPreset = Find(Presets, s.Preset);
        SelectedAccent = Find(Accents, s.Accent);
        SelectedContentStyle = Find(ContentStyles, s.Content);
        SelectedFont = Find(Fonts, s.Font);
        SelectedWidth = Find(Widths, s.Width);
        SelectedStartView = Find(StartViews, s.StartWith);
        SelectedBackupFrequency = Find(BackupFrequencies, s.Backups);
        SelectedIdle = Find(IdleChoices, s.IdleMinutes);
        SelectedGraphics = Find(GraphicsModes, s.Graphics);
        QuickCaptureOn = s.QuickCapture;
        QuickCaptureStatus = _quickCapture?.Status ?? "";
        TextSize = s.TextSize;
        BackupsToKeep = s.BackupsToKeep;
        _loading = false;
    }

    private static Choice Find(IReadOnlyList<Choice> choices, object value) =>
        choices.FirstOrDefault(c => c.Value.Equals(value)) ?? choices[0];

    /// <summary>Called when the page opens: what may have changed meanwhile (backups).</summary>
    public void Refresh()
    {
        var (count, latest) = _backup.Describe();
        BackupStatus = count == 0
            ? "No backups yet"
            : $"{count} backup{(count == 1 ? "" : "s")} · latest {Describe(latest)}";
    }

    private static string Describe(DateTimeOffset? when) => when is not { } at
        ? "unknown"
        : at.Date == DateTime.Today ? $"today at {at:HH:mm}"
        : at.Date == DateTime.Today.AddDays(-1) ? $"yesterday at {at:HH:mm}"
        : $"{at:MMM d} at {at:HH:mm}";

    /// <summary>The settings as currently chosen on the page.</summary>
    public AppSettings Current => _settings.Current with
    {
        Theme = (AppTheme)SelectedTheme.Value,
        Preset = (ThemePreset)SelectedPreset.Value,
        Accent = (AccentColor)SelectedAccent.Value,
        Content = (ContentStyle)SelectedContentStyle.Value,
        Font = (EditorFont)SelectedFont.Value,
        Width = (PageWidth)SelectedWidth.Value,
        StartWith = (StartView)SelectedStartView.Value,
        Backups = (BackupFrequency)SelectedBackupFrequency.Value,
        IdleMinutes = (int)SelectedIdle.Value,
        Graphics = (GraphicsMode)SelectedGraphics.Value,
        QuickCapture = QuickCaptureOn,
        TextSize = Math.Round(TextSize),
        BackupsToKeep = (int)Math.Clamp(BackupsToKeep, 1, 365)
    };

    // Any change: applied right away, saved a moment later (a slider sends many changes)
    partial void OnSelectedThemeChanged(Choice value) => Changed();
    partial void OnSelectedPresetChanged(Choice value) => Changed();
    partial void OnSelectedAccentChanged(Choice value) => Changed();
    partial void OnSelectedContentStyleChanged(Choice value) => Changed();
    partial void OnSelectedFontChanged(Choice value) => Changed();
    partial void OnSelectedWidthChanged(Choice value) => Changed();
    partial void OnSelectedStartViewChanged(Choice value) => Changed();
    partial void OnSelectedBackupFrequencyChanged(Choice value) => Changed();
    partial void OnSelectedIdleChanged(Choice value) => Changed();
    partial void OnSelectedGraphicsChanged(Choice value) => Changed();

    partial void OnQuickCaptureOnChanged(bool value)
    {
        if (_loading)
            return;

        _quickCapture?.SetEnabled(value); // starts or stops listening at once
        QuickCaptureStatus = _quickCapture?.Status ?? "";
        Changed();
    }
    partial void OnTextSizeChanged(double value) => Changed();
    partial void OnBackupsToKeepChanged(decimal value) => Changed();

    private CancellationTokenSource? _pendingSave;

    private void Changed()
    {
        // A ListBox briefly has no selection while its items change: ignore that, and changes while loading
        if (_loading || SelectedTheme is null || SelectedPreset is null || SelectedAccent is null || SelectedFont is null
            || SelectedContentStyle is null
            || SelectedWidth is null || SelectedStartView is null || SelectedBackupFrequency is null || SelectedIdle is null
            || SelectedGraphics is null)
            return;

        var updated = Current;
        _theme.Apply(updated);

        _pendingSave?.Cancel();
        var cts = _pendingSave = new CancellationTokenSource();
        _ = SaveSoonAsync(updated, cts.Token);
    }

    private async Task SaveSoonAsync(AppSettings updated, CancellationToken ct)
    {
        try
        {
            await Task.Delay(300, ct);
            await Task.Run(() => _settings.SaveAsync(updated), ct);
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Saves a change still waiting (e.g. the app is closing).</summary>
    public Task FlushAsync()
    {
        if (_pendingSave is not { IsCancellationRequested: false })
            return Task.CompletedTask;
        _pendingSave.Cancel();
        return _settings.SaveAsync(Current);
    }

    [RelayCommand]
    private void ResetAppearance()
    {
        var defaults = new AppSettings();
        _loading = true;
        SelectedTheme = Find(Themes, defaults.Theme);
        SelectedPreset = Find(Presets, defaults.Preset);
        SelectedAccent = Find(Accents, defaults.Accent);
        SelectedContentStyle = Find(ContentStyles, defaults.Content);
        SelectedFont = Find(Fonts, defaults.Font);
        SelectedWidth = Find(Widths, defaults.Width);
        TextSize = defaults.TextSize;
        _loading = false;
        Changed();
    }

    private static Choice PresetChoice(ThemePreset preset)
    {
        var light = ThemePalette.SurfacesOf(preset, dark: false);
        var (label, detail) = preset switch
        {
            ThemePreset.Paper => ("Paper", "Warm, like a notebook"),
            ThemePreset.Nord => ("Nord", "Cool blue-greys"),
            ThemePreset.HighContrast => ("High contrast", "Strongest text and lines"),
            _ => ("Default", "Clean white and grey")
        };
        return new Choice(preset, label, detail)
        {
            PreviewPage = new SolidColorBrush(Color.Parse(light.Page)),
            PreviewSidebar = new SolidColorBrush(Color.Parse(light.Sidebar)),
            PreviewText = new SolidColorBrush(Color.Parse(light.Text))
        };
    }

    // ---------- Export and backups ----------

    [RelayCommand]
    private async Task ExportAllAsync()
    {
        await SaveOpenPageAsync();
        await ExportFlow.RunAsync(_export, _dialogs, pageId: null);
    }

    /// <summary>Saves the open page's pending edits before exporting (set by the main window).</summary>
    public Func<Task> SaveOpenPageAsync { get; set; } = () => Task.CompletedTask;

    /// <summary>A backup on top of the automatic ones, e.g. before a big reorganisation.</summary>
    [RelayCommand]
    private async Task BackUpNowAsync()
    {
        await SaveOpenPageAsync();
        await Task.Run(() => _backup.BackUpNowAsync(Current.BackupsToKeep));
        Refresh();
    }

    [RelayCommand]
    private Task OpenBackupsFolderAsync()
    {
        Directory.CreateDirectory(_backup.Folder); // before the first backup it doesn't exist yet
        return _dialogs.OpenFolderAsync(_backup.Folder);
    }

    [RelayCommand]
    private Task OpenDataFolderAsync() => _dialogs.OpenFolderAsync(DataFolder);
}
