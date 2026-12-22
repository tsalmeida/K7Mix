using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using K7Mix.Core;
using Windows.Media;

namespace K7Mix;

internal enum MediaCommand
{
    PlayPause,
    Play,
    Pause,
    Stop,
    Next,
    Previous,
}

/// <summary>
/// Keyboard media keys. The low-level hook sees the virtual keys while another
/// window is in front. The window procedure sees WM_APPCOMMAND when this window
/// is. Windows also asks the system media session when nobody else took the key.
/// Keys are taken while this window is in front, or while the tape is playing or
/// paused, and left alone otherwise so another player keeps them.
/// </summary>
internal sealed class MediaKeyListener : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSysKeyDown = 0x0104;
    private const int WmSysKeyUp = 0x0105;
    private const int WmAppCommand = 0x0319;

    private readonly Window _window;
    private readonly Func<bool> _sessionOpen;
    private readonly HookProc _hookProc;
    private readonly Win32Properties.CustomWndProcHookCallback _wndProc;
    private readonly Dictionary<int, long> _swallowedAt = [];
    private IntPtr _hook;
    private MediaCommand _lastCommand;
    private long _lastCommandAt = long.MinValue;
    private bool _disposed;
    private SystemMediaTransportControls? _session;

    public event Action<MediaCommand>? Pressed;

    public MediaKeyListener(Window window, Func<bool> sessionOpen)
    {
        _window = window;
        _sessionOpen = sessionOpen;
        _hookProc = OnHook;
        _wndProc = OnWndProc;
        _hook = SetWindowsHookEx(WhKeyboardLl, _hookProc, IntPtr.Zero, 0);
        if (_hook == IntPtr.Zero)
            AppLog.Info("Media-key hook was not installed (error " + Marshal.GetLastWin32Error() + ").");
        Win32Properties.AddWndProcHookCallback(window, _wndProc);
        TryAttachSession();
    }

    public void UpdateSession(TransportState state, string title, string album)
    {
        if (_session is null) return;
        try
        {
            _session.PlaybackStatus = state switch
            {
                TransportState.Playing => MediaPlaybackStatus.Playing,
                TransportState.Paused => MediaPlaybackStatus.Paused,
                _ => MediaPlaybackStatus.Stopped,
            };
            _session.IsEnabled = state != TransportState.Stopped;
            var updater = _session.DisplayUpdater;
            updater.Type = MediaPlaybackType.Music;
            updater.MusicProperties.Title = title;
            updater.MusicProperties.Artist = album;
            updater.Update();
        }
        catch (Exception ex)
        {
            AppLog.Error("Media session", ex);
            DetachSession();
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }
        Win32Properties.RemoveWndProcHookCallback(_window, _wndProc);
        DetachSession();
    }

    private void TryAttachSession()
    {
        try
        {
            var hwnd = _window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero) return;
            _session = SystemMediaTransportControlsInterop.GetForWindow(hwnd);
            _session.IsPlayEnabled = true;
            _session.IsPauseEnabled = true;
            _session.IsStopEnabled = true;
            _session.IsNextEnabled = true;
            _session.IsPreviousEnabled = true;
            _session.IsEnabled = false;
            _session.PlaybackStatus = MediaPlaybackStatus.Stopped;
            _session.ButtonPressed += OnSessionButton;
        }
        catch (Exception ex)
        {
            AppLog.Error("Media session", ex);
            _session = null;
        }
    }

    private void DetachSession()
    {
        if (_session is null) return;
        _session.ButtonPressed -= OnSessionButton;
        try { _session.IsEnabled = false; } catch { /* the window may already be gone */ }
        _session = null;
    }

    private void OnSessionButton(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        var command = args.Button switch
        {
            SystemMediaTransportControlsButton.Play => MediaCommand.Play,
            SystemMediaTransportControlsButton.Pause => MediaCommand.Pause,
            SystemMediaTransportControlsButton.Stop => MediaCommand.Stop,
            SystemMediaTransportControlsButton.Next => MediaCommand.Next,
            SystemMediaTransportControlsButton.Previous => MediaCommand.Previous,
            _ => (MediaCommand?)null,
        };
        if (command is not { } found) return;
        Dispatcher.UIThread.Post(() => Raise(found));
    }

    private bool TakeKeys()
    {
        try
        {
            if (_sessionOpen()) return true;
            var hwnd = _window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            return hwnd != IntPtr.Zero && GetForegroundWindow() == hwnd;
        }
        catch
        {
            return false;
        }
    }

    private IntPtr OnHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var message = unchecked((int)wParam);
            var info = Marshal.PtrToStructure<KbdLlHook>(lParam);
            var vk = unchecked((int)info.vkCode);
            if (message is WmKeyUp or WmSysKeyUp)
            {
                if (_swallowedAt.Remove(vk)) return (IntPtr)1;
            }
            else if (message is WmKeyDown or WmSysKeyDown && FromVirtualKey(vk) is { } command)
            {
                // Held keys repeat. A gap this long means the key-up was missed,
                // so the next press is a new one rather than another repeat.
                var now = Environment.TickCount64;
                var repeat = _swallowedAt.TryGetValue(vk, out var at) && now - at < 500;
                if (TakeKeys())
                {
                    _swallowedAt[vk] = now;
                    if (!repeat) Dispatcher.UIThread.Post(() => Raise(command));
                    return (IntPtr)1;
                }
                _swallowedAt.Remove(vk);
            }
        }
        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private IntPtr OnWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmAppCommand && FromAppCommand(AppCommandOf(lParam)) is { } app && TakeKeys())
        {
            Dispatcher.UIThread.Post(() => Raise(app));
            handled = true;
            return (IntPtr)1;
        }
        if (msg is WmKeyDown or WmSysKeyDown && FromVirtualKey(unchecked((int)wParam)) is { } key && TakeKeys())
        {
            Dispatcher.UIThread.Post(() => Raise(key));
            handled = true;
        }
        return IntPtr.Zero;
    }

    /// <summary>
    /// One physical press arrives twice when the hook and the session, or the
    /// hook and WM_APPCOMMAND, both see it. A second press of the same key is
    /// still taken once the gap is longer than this.
    /// </summary>
    private void Raise(MediaCommand command)
    {
        if (_disposed) return;
        var now = Environment.TickCount64;
        if (command == _lastCommand && now - _lastCommandAt < 200) return;
        _lastCommand = command;
        _lastCommandAt = now;
        Pressed?.Invoke(command);
    }

    private static MediaCommand? FromVirtualKey(int vk) => vk switch
    {
        0xB0 => MediaCommand.Next,
        0xB1 => MediaCommand.Previous,
        0xB2 => MediaCommand.Stop,
        0xB3 => MediaCommand.PlayPause,
        _ => null,
    };

    private static MediaCommand? FromAppCommand(int command) => command switch
    {
        11 => MediaCommand.Next,
        12 => MediaCommand.Previous,
        13 => MediaCommand.Stop,
        14 => MediaCommand.PlayPause,
        46 => MediaCommand.Play,
        47 => MediaCommand.Pause,
        _ => null,
    };

    private static int AppCommandOf(IntPtr lParam)
    {
        var low = unchecked((int)((nint)lParam & 0xFFFFFFFF));
        return (low >> 16) & 0x0FFF;
    }

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHook
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public nuint extra;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll")]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
