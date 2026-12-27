using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using ScreenLingoG.App.Interop;
using ScreenLingoG.Core;

namespace ScreenLingoG.App.Services;

public enum HotkeyAction
{
    ScreenToggle,
    InputConvert,
    Screenshot,
    ShowOriginal
}

public sealed record HotkeyGesture(uint Modifiers, uint VirtualKey)
{
    private static readonly (uint Flag, string Name)[] ModifierNames =
    [
        (NativeMethods.MOD_CONTROL, "Ctrl"),
        (NativeMethods.MOD_ALT, "Alt"),
        (NativeMethods.MOD_SHIFT, "Shift"),
        (NativeMethods.MOD_WIN, "Win")
    ];

    public string Display
    {
        get
        {
            var parts = new List<string>();
            foreach ((uint flag, string name) in ModifierNames)
            {
                if ((Modifiers & flag) != 0)
                {
                    parts.Add(name);
                }
            }

            parts.Add(KeyName(VirtualKey));
            return string.Join("+", parts);
        }
    }

    public static HotkeyGesture Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException("快捷键不能为空。");
        }

        string[] parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            throw new FormatException("快捷键格式无效。");
        }

        uint modifiers = 0;
        foreach (string part in parts[..^1])
        {
            modifiers |= part.ToLowerInvariant() switch
            {
                "ctrl" or "control" => NativeMethods.MOD_CONTROL,
                "alt" => NativeMethods.MOD_ALT,
                "shift" => NativeMethods.MOD_SHIFT,
                "win" or "windows" or "super" => NativeMethods.MOD_WIN,
                _ => throw new FormatException($"未知修饰键：{part}。")
            };
        }

        string keyText = parts[^1];
        if (keyText.Length == 1 && char.IsDigit(keyText[0]))
        {
            keyText = "D" + keyText;
        }

        if (!Enum.TryParse(keyText, ignoreCase: true, out Key key) || key is Key.None or Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            throw new FormatException($"未知按键：{parts[^1]}。");
        }

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0)
        {
            throw new FormatException($"未知按键：{parts[^1]}。");
        }

        return new HotkeyGesture(modifiers, vk);
    }

    public static HotkeyGesture FromKeyEvent(KeyEventArgs e, ModifierKeys modifiers)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        uint mods = 0;
        if ((modifiers & ModifierKeys.Control) != 0) mods |= NativeMethods.MOD_CONTROL;
        if ((modifiers & ModifierKeys.Alt) != 0) mods |= NativeMethods.MOD_ALT;
        if ((modifiers & ModifierKeys.Shift) != 0) mods |= NativeMethods.MOD_SHIFT;
        if ((modifiers & ModifierKeys.Windows) != 0) mods |= NativeMethods.MOD_WIN;
        return new HotkeyGesture(mods, vk);
    }

    private static string KeyName(uint virtualKey)
    {
        Key key = KeyInterop.KeyFromVirtualKey((int)virtualKey);
        if (key is >= Key.D0 and <= Key.D9)
        {
            return ((char)('0' + (key - Key.D0))).ToString();
        }

        if (key is >= Key.NumPad0 and <= Key.NumPad9)
        {
            return "NumPad" + (key - Key.NumPad0);
        }

        return key.ToString();
    }
}

public sealed class HotkeyService : IDisposable
{
    private const int BaseId = 0x534C;
    private readonly Dictionary<HotkeyAction, HotkeyGesture> gestures = [];
    private readonly Dictionary<HotkeyAction, string> errors = [];
    private readonly Dictionary<int, HotkeyAction> actionsById = [];
    private HwndSource? source;
    private IntPtr hwnd;
    private bool initialized;
    private bool suspended;

    public event EventHandler<HotkeyAction>? Pressed;

    public event EventHandler? Changed;

    public IReadOnlyDictionary<HotkeyAction, string> Errors => errors;

    public HotkeyGesture? GetGesture(HotkeyAction action) =>
        gestures.TryGetValue(action, out HotkeyGesture? gesture) ? gesture : null;

    public void Initialize(Window window, HotkeySettings settings)
    {
        if (initialized)
        {
            return;
        }

        hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            throw new InvalidOperationException("主窗口还没有窗口句柄，无法注册快捷键。");
        }

        source = HwndSource.FromHwnd(hwnd);
        if (source is null)
        {
            throw new InvalidOperationException("无法挂接主窗口消息循环。");
        }

        source.AddHook(WndProc);
        initialized = true;
        Reload(settings);
    }

    public void Reload(HotkeySettings settings)
    {
        if (!initialized)
        {
            return;
        }

        UnregisterAll();
        gestures.Clear();
        errors.Clear();

        foreach ((HotkeyAction action, string text) in new[]
                 {
                     (HotkeyAction.ScreenToggle, settings.ScreenToggle),
                     (HotkeyAction.InputConvert, settings.InputConvert),
                     (HotkeyAction.Screenshot, settings.Screenshot),
                     (HotkeyAction.ShowOriginal, settings.ShowOriginal)
                 })
        {
            try
            {
                HotkeyGesture gesture = HotkeyGesture.Parse(text);
                gestures[action] = gesture;
            }
            catch (Exception ex)
            {
                errors[action] = $"快捷键格式无效（{text}）：{ex.Message}";
            }
        }

        foreach ((HotkeyAction action, HotkeyGesture gesture) in gestures.ToArray())
        {
            if (gestures.Any(kv => kv.Key != action && kv.Value == gesture))
            {
                errors[action] = $"快捷键 {gesture.Display} 与其他功能冲突。";
                gestures.Remove(action);
            }
        }

        foreach ((HotkeyAction action, HotkeyGesture gesture) in gestures.ToArray())
        {
            if (!TryRegister(action, gesture, out string error))
            {
                errors[action] = error;
                gestures.Remove(action);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Temporarily unregisters all global hotkeys so a recorder dialog can receive keys.</summary>
    public void Suspend()
    {
        if (!initialized || suspended)
        {
            return;
        }

        UnregisterAll();
        suspended = true;
    }

    public void Resume()
    {
        if (!initialized || !suspended)
        {
            return;
        }

        suspended = false;
        errors.Clear();
        foreach ((HotkeyAction action, HotkeyGesture gesture) in gestures.ToArray())
        {
            if (gestures.Any(kv => kv.Key != action && kv.Value == gesture))
            {
                errors[action] = $"快捷键 {gesture.Display} 与其他功能冲突。";
                gestures.Remove(action);
                continue;
            }

            if (!TryRegister(action, gesture, out string error))
            {
                errors[action] = error;
                gestures.Remove(action);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Attempts to change one hotkey. The old hotkey is restored if registration fails.</summary>
    public bool TryUpdate(HotkeyAction action, HotkeyGesture gesture, out string error)
    {
        error = string.Empty;
        if (!initialized)
        {
            error = "快捷键服务尚未初始化。";
            return false;
        }

        if (gesture.VirtualKey == 0)
        {
            error = "请按下一个有效按键。";
            return false;
        }

        if (gestures.Any(kv => kv.Key != action && kv.Value == gesture))
        {
            error = $"快捷键 {gesture.Display} 已被其他功能使用。";
            return false;
        }

        if (suspended)
        {
            gestures[action] = gesture;
            errors.Remove(action);
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        HotkeyGesture? old = gestures.TryGetValue(action, out HotkeyGesture? oldGesture) ? oldGesture : null;
        if (old == gesture)
        {
            return true;
        }

        if (old is not null)
        {
            Unregister(action);
        }

        if (!TryRegister(action, gesture, out error))
        {
            gestures.Remove(action);
            if (old is not null && TryRegister(action, old, out _))
            {
                gestures[action] = old;
            }

            Changed?.Invoke(this, EventArgs.Empty);
            return false;
        }

        gestures[action] = gesture;
        errors.Remove(action);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private bool TryRegister(HotkeyAction action, HotkeyGesture gesture, out string error)
    {
        int id = BaseId + (int)action;
        uint modifiers = gesture.Modifiers | NativeMethods.MOD_NOREPEAT;
        if (!NativeMethods.RegisterHotKey(hwnd, id, modifiers, gesture.VirtualKey))
        {
            error = $"注册快捷键 {gesture.Display} 失败，可能已被其他程序占用。";
            return false;
        }

        actionsById[id] = action;
        error = string.Empty;
        return true;
    }

    private void Unregister(HotkeyAction action)
    {
        int id = BaseId + (int)action;
        _ = NativeMethods.UnregisterHotKey(hwnd, id);
        actionsById.Remove(id);
    }

    private void UnregisterAll()
    {
        foreach (int id in actionsById.Keys.ToArray())
        {
            _ = NativeMethods.UnregisterHotKey(hwnd, id);
        }

        actionsById.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (actionsById.TryGetValue(id, out HotkeyAction action))
            {
                handled = true;
                try
                {
                    Pressed?.Invoke(this, action);
                }
                catch
                {
                    // A hotkey handler must never take down the message loop.
                }
            }
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (!initialized)
        {
            return;
        }

        initialized = false;
        try
        {
            source?.RemoveHook(WndProc);
        }
        catch
        {
            // The HWND may already be gone during shutdown.
        }

        UnregisterAll();
        source = null;
        hwnd = IntPtr.Zero;
    }
}
