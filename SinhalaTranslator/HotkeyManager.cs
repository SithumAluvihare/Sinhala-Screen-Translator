using System.Windows.Input;
using System.Windows.Interop;

namespace SinhalaTranslator;

/// <summary>
/// Registers a system-wide shortcut (works while any other app has focus) using a hidden
/// message-only window, and raises <see cref="Pressed"/> when it is used.
/// </summary>
public sealed class HotkeyManager : IDisposable
{
    private const int HotkeyId = 0x5354;   // any app-unique number
    private readonly HwndSource _window;
    private bool _registered;

    public event EventHandler? Pressed;

    public HotkeyManager()
    {
        var parameters = new HwndSourceParameters("SinhalaTranslatorHotkey")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
            ParentWindow = Native.HWND_MESSAGE,
        };
        _window = new HwndSource(parameters);
        _window.AddHook(WndProc);
    }

    /// <summary>Returns false if another app already owns the shortcut.</summary>
    public bool Register(ModifierKeys modifiers, Key key)
    {
        Unregister();
        uint flags = Native.MOD_NOREPEAT;
        if (modifiers.HasFlag(ModifierKeys.Control)) flags |= Native.MOD_CONTROL;
        if (modifiers.HasFlag(ModifierKeys.Shift)) flags |= Native.MOD_SHIFT;
        if (modifiers.HasFlag(ModifierKeys.Alt)) flags |= Native.MOD_ALT;
        if (modifiers.HasFlag(ModifierKeys.Windows)) flags |= Native.MOD_WIN;

        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        _registered = Native.RegisterHotKey(_window.Handle, HotkeyId, flags, virtualKey);
        return _registered;
    }

    private void Unregister()
    {
        if (_registered)
        {
            Native.UnregisterHotKey(_window.Handle, HotkeyId);
            _registered = false;
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke(this, EventArgs.Empty);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }
}
