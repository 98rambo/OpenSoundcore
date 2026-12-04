using System.Runtime.InteropServices;

namespace OpenSoundcore.Services;

/// <summary>System-wide hotkeys via RegisterHotKey.</summary>
public sealed class HotkeyService : NativeWindow, IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x1, ModControl = 0x2, ModShift = 0x4, ModWin = 0x8, ModNoRepeat = 0x4000;

    private readonly Dictionary<int, string> _registered = new();
    private readonly Action<string> _onHotkey;
    private int _nextId = 1;

    public HotkeyService(Action<string> onHotkey)
    {
        _onHotkey = onHotkey;
        CreateHandle(new CreateParams());
    }

    /// <summary>Re-registers all hotkeys from the config. Returns the action ids that failed to register.</summary>
    public List<string> Apply()
    {
        UnregisterAll();
        var failed = new List<string>();
        if (!Config.Current.HotkeysEnabled) return failed;
        foreach (var (action, text) in Config.Current.Hotkeys)
        {
            if (string.IsNullOrWhiteSpace(text)) continue;
            var hotkey = Hotkey.Parse(text);
            if (hotkey == null)
            {
                failed.Add(action);
                continue;
            }
            int id = _nextId++;
            if (RegisterHotKey(Handle, id, ToModifiers(hotkey) | ModNoRepeat, (uint)hotkey.Key))
                _registered[id] = action;
            else
            {
                Log.Warn($"Hotkey {text} for {action} is already in use");
                failed.Add(action);
            }
        }
        return failed;
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered.Keys) UnregisterHotKey(Handle, id);
        _registered.Clear();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey && _registered.TryGetValue((int)m.WParam, out var action))
        {
            _onHotkey(action);
            return;
        }
        base.WndProc(ref m);
    }

    private static uint ToModifiers(Hotkey hotkey)
    {
        uint mods = 0;
        if (hotkey.Ctrl) mods |= ModControl;
        if (hotkey.Alt) mods |= ModAlt;
        if (hotkey.Shift) mods |= ModShift;
        if (hotkey.Win) mods |= ModWin;
        return mods;
    }

    public void Dispose()
    {
        UnregisterAll();
        DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}

public sealed record Hotkey(bool Ctrl, bool Alt, bool Shift, bool Win, Keys Key)
{
    public bool HasModifier => Ctrl || Alt || Shift || Win;

    public override string ToString()
    {
        var parts = new List<string>();
        if (Ctrl) parts.Add("Ctrl");
        if (Alt) parts.Add("Alt");
        if (Shift) parts.Add("Shift");
        if (Win) parts.Add("Win");
        parts.Add(Key is >= Keys.D0 and <= Keys.D9 ? ((char)('0' + (Key - Keys.D0))).ToString() : Key.ToString());
        return string.Join("+", parts);
    }

    /// <summary>Hotkeys without modifiers are only allowed for function and media keys.</summary>
    public bool IsValid => Key != Keys.None && (HasModifier || Key is >= Keys.F1 and <= Keys.F24
        || Key is Keys.MediaNextTrack or Keys.MediaPlayPause or Keys.MediaPreviousTrack or Keys.MediaStop
            or Keys.LaunchApplication1 or Keys.LaunchApplication2);

    public static Hotkey? Parse(string text)
    {
        bool ctrl = false, alt = false, shift = false, win = false;
        Keys key = Keys.None;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl": case "control": ctrl = true; break;
                case "alt": alt = true; break;
                case "shift": shift = true; break;
                case "win": win = true; break;
                default:
                    if (raw.Length == 1 && char.IsAsciiDigit(raw[0])) key = Keys.D0 + (raw[0] - '0');
                    else if (!Enum.TryParse(raw, true, out key)) return null;
                    break;
            }
        }
        var hotkey = new Hotkey(ctrl, alt, shift, win, key);
        return hotkey.IsValid ? hotkey : null;
    }

    public static Hotkey FromKeyEvent(KeyEventArgs e, bool win) =>
        new(e.Control, e.Alt, e.Shift, win, e.KeyCode);
}
