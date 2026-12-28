using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Win32;

namespace NetNote.Settings;

/// <summary>A key combination that works in any program (not only while NetNote has the focus).</summary>
public interface IGlobalHotkey : IDisposable
{
    /// <summary>The combination was pressed (on the thread that registered it).</summary>
    event Action? Pressed;

    /// <summary>Starts listening; false when another program already has the combination, or this system can't do it.</summary>
    bool Register(Window window);

    void Unregister();
}

/// <summary>Windows: Ctrl+Alt+Space, through user32's RegisterHotKey; the message arrives at the main window.</summary>
public sealed partial class WindowsGlobalHotkey : IGlobalHotkey
{
    private const int HotkeyId = 0x4E4E; // "NN"
    private const uint ModAlt = 0x0001, ModControl = 0x0002, ModNoRepeat = 0x4000;
    private const uint VkSpace = 0x20;
    private const uint WmHotkey = 0x0312;

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnregisterHotKey(nint window, int id);

    private nint _handle;
    private Window? _hooked;

    public event Action? Pressed;

    public bool Register(Window window)
    {
        Unregister();
        if (window.TryGetPlatformHandle()?.Handle is not { } handle || handle == 0)
            return false;

        if (_hooked != window)
        {
            Win32Properties.AddWndProcHookCallback(window, WndProc);
            _hooked = window;
        }

        if (!RegisterHotKey(handle, HotkeyId, ModControl | ModAlt | ModNoRepeat, VkSpace))
            return false; // most likely another program has it (error 1409)

        _handle = handle;
        return true;
    }

    public void Unregister()
    {
        if (_handle != 0)
            UnregisterHotKey(_handle, HotkeyId);
        _handle = 0;
    }

    private nint WndProc(nint window, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }

        return 0;
    }

    public void Dispose()
    {
        Unregister();
        if (_hooked is { } window)
            Win32Properties.RemoveWndProcHookCallback(window, WndProc);
        _hooked = null;
    }
}

/// <summary>Systems without a global hotkey here: quick capture is simply not offered.</summary>
public sealed class NoGlobalHotkey : IGlobalHotkey
{
    public event Action? Pressed { add { } remove { } }
    public bool Register(Window window) => false;
    public void Unregister() { }
    public void Dispose() { }
}
