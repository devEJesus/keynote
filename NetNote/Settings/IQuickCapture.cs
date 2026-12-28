using Avalonia.Controls;
using Avalonia.Threading;
using NetNote.Core.Services;
using NetNote.ViewModels;
using NetNote.Views;
using Page = NetNote.Core.Models.Page;

namespace NetNote.Settings;

/// <summary>Quick capture: the hotkey, and the small window it opens.</summary>
public interface IQuickCapture
{
    /// <summary>Starts or stops listening for the hotkey (the setting).</summary>
    void SetEnabled(bool enabled);

    /// <summary>What to tell the person in Settings: the shortcut, or why it isn't working.</summary>
    string Status { get; }

    /// <summary>A note was added to this page (the one that is open may need to show it).</summary>
    event Action<Page>? Captured;

    /// <summary>Opens the box (what the hotkey does).</summary>
    void Show();
}

public sealed class QuickCaptureCoordinator(IGlobalHotkey hotkey, QuickCaptureService capture) : IQuickCapture
{
    public const string Shortcut = "Ctrl+Alt+Space";

    private Window? _main;
    private bool _enabled;
    private bool _listening;
    private QuickCaptureWindow? _open;

    public string Status { get; private set; } = "";
    public event Action<Page>? Captured;

    /// <summary>The box, while it is open (the tests look at it).</summary>
    internal QuickCaptureWindow? OpenWindow => _open is { IsVisible: true } ? _open : null;

    /// <summary>Called once the main window exists (the hotkey is registered to it).</summary>
    public void Attach(Window main, bool enabled)
    {
        _main = main;
        if (!_listening)
        {
            hotkey.Pressed += () => Dispatcher.UIThread.Post(Show);
            _listening = true;
        }

        SetEnabled(enabled);
    }

    public void SetEnabled(bool enabled)
    {
        _enabled = enabled;
        if (_main is null)
            return; // Attach will start it

        if (!enabled)
        {
            hotkey.Unregister();
            Status = "Off";
            return;
        }

        Status = hotkey.Register(_main)
            ? $"{Shortcut} opens a box to jot a note into today's page, from any program"
            : $"{Shortcut} isn't available (another program may use it)";
    }

    public void Show()
    {
        if (_open is { IsVisible: true } already)
        {
            already.Activate();
            return;
        }

        var model = new QuickCaptureViewModel(capture);
        var window = _open = new QuickCaptureWindow { DataContext = model };
        model.Done += page =>
        {
            window.Close();
            if (page is not null)
                Captured?.Invoke(page);
        };
        window.Closed += (_, _) => _open = null;
        window.Show();
        window.Activate();
    }
}
