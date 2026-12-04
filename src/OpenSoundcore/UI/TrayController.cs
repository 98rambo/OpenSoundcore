using OpenSoundcore.Protocol;
using OpenSoundcore.Services;

namespace OpenSoundcore.UI;

/// <summary>System tray icon, menu, notifications and optional per-earbud battery icons.</summary>
public sealed class TrayController : IDisposable
{
    private readonly DeviceManager _manager;
    private readonly AppActions _actions;
    private readonly Action _showSettings;
    private readonly Action _exit;
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly Dictionary<string, NotifyIcon> _batteryIcons = new();
    private Icon? _currentIcon;
    private string _iconKey = "";
    private bool _lowBatteryNotified;

    public TrayController(DeviceManager manager, AppActions actions, Action showSettings, Action exit)
    {
        _manager = manager;
        _actions = actions;
        _showSettings = showSettings;
        _exit = exit;

        _menu = new ContextMenuStrip { ShowCheckMargin = true, ShowImageMargin = false };
        _menu.Opening += (_, _) => BuildMenu();

        _icon = new NotifyIcon { ContextMenuStrip = _menu, Visible = true, Text = "OpenSoundcore" };
        _icon.MouseClick += OnIconClick;

        _manager.Changed += Refresh;
        _manager.Connected += OnConnected;
        Config.Changed += Refresh;
        Refresh();
    }

    public void ShowNotification(string title, string text, ToolTipIcon icon = ToolTipIcon.Info) =>
        _icon.ShowBalloonTip(4000, title, text, icon);

    private void OnIconClick(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        switch (Config.Current.TrayLeftClick)
        {
            case "menu":
                ShowMenu();
                break;
            case "none":
                break;
            case "settings":
                _showSettings();
                break;
            default:
                _ = _actions.RunAsync(Config.Current.TrayLeftClick);
                break;
        }
    }

    private void ShowMenu()
    {
        // NotifyIcon.ShowContextMenu is private; reflection keeps the native positioning behaviour.
        typeof(NotifyIcon).GetMethod("ShowContextMenu", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            ?.Invoke(_icon, null);
    }

    // ------------------------------------------------------------------ icon + tooltip

    public void Refresh()
    {
        var state = _manager.State;
        var visual = _manager.Status switch
        {
            ConnectionStatus.NoDevice => TrayVisual.NoDevice,
            ConnectionStatus.Connecting => TrayVisual.Connecting,
            ConnectionStatus.Connected => TrayVisual.Connected,
            _ => TrayVisual.Disconnected,
        };
        int? battery = state?.MinBatteryPercent;
        bool charging = state?.AnyCharging == true;
        var key = $"{visual}|{battery}|{charging}|{Config.Current.TrayIconColor}|{Config.Current.TrayShowBatteryBar}|{IconFactory.TraySize}";
        if (key != _iconKey)
        {
            _iconKey = key;
            var old = _currentIcon;
            _currentIcon = IconFactory.TrayIcon(visual, battery, charging);
            _icon.Icon = _currentIcon;
            old?.Dispose();
        }
        _icon.Text = Truncate(BuildTooltip(state), 127);
        UpdateBatteryIcons(state);
        CheckLowBattery(state);
    }

    private string BuildTooltip(DeviceState? state)
    {
        var name = string.IsNullOrEmpty(_manager.DeviceName) ? "OpenSoundcore" : _manager.DeviceName;
        return _manager.Status switch
        {
            ConnectionStatus.NoDevice => $"OpenSoundcore\n{L.T("No device selected")}",
            ConnectionStatus.Connecting => $"{name}\n{L.T("Connecting…")}",
            ConnectionStatus.Disconnected => $"{name}\n{L.T("Disconnected")}",
            _ => $"{name}\n{BatteryLine(state)}",
        };
    }

    private static string BatteryLine(DeviceState? state)
    {
        if (state == null) return L.T("Connected");
        var parts = new List<string>();
        if (state.Left != null) parts.Add($"L {Battery(state.Left)}");
        if (state.Right != null) parts.Add($"R {Battery(state.Right)}");
        if (state.Case != null) parts.Add($"{L.T("Case")} {Battery(state.Case)}");
        return parts.Count == 0 ? L.T("Connected") : string.Join("  ", parts);
    }

    private static string Battery(BatteryInfo b) => $"{b.Percent}%" + (b.Charging == true ? "⚡" : "");

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private void UpdateBatteryIcons(DeviceState? state)
    {
        var c = Config.Current;
        var wanted = new List<(string Key, BatteryInfo Info, string Title)>();
        if (c.TrayBatteryIcons && _manager.Status == ConnectionStatus.Connected && state != null)
        {
            if (c.TrayBatteryLeft && state.Left != null) wanted.Add(("left", state.Left, L.T("Left earbud")));
            if (c.TrayBatteryRight && state.Right != null) wanted.Add(("right", state.Right, L.T("Right earbud")));
            if (c.TrayBatteryCase && state.Case != null) wanted.Add(("case", state.Case, L.T("Charging case")));
        }

        foreach (var key in _batteryIcons.Keys.Except(wanted.Select(w => w.Key)).ToList())
        {
            _batteryIcons[key].Visible = false;
            _batteryIcons[key].Icon?.Dispose();
            _batteryIcons[key].Dispose();
            _batteryIcons.Remove(key);
        }

        foreach (var (key, info, title) in wanted)
        {
            if (!_batteryIcons.TryGetValue(key, out var icon))
            {
                icon = new NotifyIcon { ContextMenuStrip = _menu };
                icon.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) _showSettings(); };
                _batteryIcons[key] = icon;
            }
            var tag = $"{info.Percent}|{c.TrayBatteryTextColor}|{c.TrayBatteryBackColor}|{c.TrayBatteryTransparent}|{c.TrayBatteryBold}|{c.TrayBatteryTextSize}";
            if (icon.Tag as string != tag)
            {
                var old = icon.Icon;
                icon.Icon = IconFactory.NumberIcon(info.Percent);
                icon.Tag = tag;
                old?.Dispose();
            }
            icon.Text = $"{title}: {Battery(info)}";
            icon.Visible = true;
        }
    }

    private void CheckLowBattery(DeviceState? state)
    {
        var min = state?.MinBatteryPercent;
        if (min == null || _manager.Status != ConnectionStatus.Connected) return;
        int threshold = Config.Current.LowBatteryThreshold;
        if (min <= threshold && !state!.AnyCharging)
        {
            if (!_lowBatteryNotified && Config.Current.NotifyLowBattery)
                ShowNotification(_manager.DeviceName, L.F("Low battery: {0}%", min), ToolTipIcon.Warning);
            _lowBatteryNotified = true;
        }
        else if (min > threshold + 5)
        {
            _lowBatteryNotified = false;
        }
    }

    private void OnConnected()
    {
        if (!Config.Current.NotifyOnConnect) return;
        ShowNotification(_manager.DeviceName, $"{L.T("Connected")}. {BatteryLine(_manager.State)}");
    }

    // ------------------------------------------------------------------ context menu

    /// <summary>Diagnostic (--screenshots): builds the menu twice and saves a picture of it.</summary>
    public void SaveMenuSnapshot(string path)
    {
        BuildMenu();
        BuildMenu(); // rebuilding must keep working (it used to dispose items while enumerating them)
        var size = _menu.GetPreferredSize(Size.Empty);
        _menu.Size = size;
        _menu.PerformLayout();
        using var bitmap = new Bitmap(size.Width, size.Height);
        _menu.DrawToBitmap(bitmap, new Rectangle(Point.Empty, size));
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private void BuildMenu()
    {
        _menu.SuspendLayout();
        // Dispose() removes an item from its owner, so detach everything first
        var old = _menu.Items.Cast<ToolStripItem>().ToArray();
        _menu.Items.Clear();
        foreach (var item in old) item.Dispose();
        var state = _manager.State;
        var status = _manager.Status;
        var c = Config.Current;

        var title = new ToolStripMenuItem(string.IsNullOrEmpty(_manager.DeviceName) ? "OpenSoundcore" : _manager.DeviceName)
        {
            Enabled = false,
        };
        title.Font = new Font(title.Font, FontStyle.Bold);
        _menu.Items.Add(title);

        if (status == ConnectionStatus.Connected && state != null)
        {
            if (state.Left != null) _menu.Items.Add(Disabled($"{L.T("Left earbud")}: {Battery(state.Left)}"));
            if (state.Right != null) _menu.Items.Add(Disabled($"{L.T("Right earbud")}: {Battery(state.Right)}"));
            if (state.Case != null) _menu.Items.Add(Disabled($"{L.T("Charging case")}: {Battery(state.Case)}"));
        }
        else
        {
            _menu.Items.Add(Disabled(status switch
            {
                ConnectionStatus.NoDevice => L.T("No device selected"),
                ConnectionStatus.Connecting => L.T("Connecting…"),
                _ => L.T("Disconnected"),
            }));
        }
        _menu.Items.Add(new ToolStripSeparator());

        if (status == ConnectionStatus.Connected && state?.SoundModes is { } modes)
        {
            foreach (var (mode, label) in SoundModeNames())
            {
                var m = mode;
                _menu.Items.Add(Check(label, modes.Ambient == m, () => _manager.RunAsync(s => s.SetAmbientModeAsync(m))));
            }
            _menu.Items.Add(new ToolStripSeparator());
        }

        if (status == ConnectionStatus.Connected && state != null)
        {
            if (c.TrayShowEqualizer && state.Equalizer != null) _menu.Items.Add(BuildEqualizerMenu(state.Equalizer));
            if (state.GamingMode != null)
                _menu.Items.Add(Check(L.T("Gaming mode"), state.GamingMode.Value,
                    () => _manager.RunAsync(s => s.SetGamingModeAsync(!state.GamingMode.Value))));
            if (c.TrayShowDualConnect && state.DualConnectionsEnabled != null) _menu.Items.Add(BuildDualMenu(state));
            _menu.Items.Add(new ToolStripSeparator());
        }

        if (_manager.DeviceAddress != null)
        {
            if (status == ConnectionStatus.Connected)
                _menu.Items.Add(Item(L.T("Disconnect"), () => _manager.DisconnectAsync(disconnectAudio: true)));
            else if (status != ConnectionStatus.Connecting)
                _menu.Items.Add(Item(L.T("Connect"), () => _manager.ConnectAsync(userInitiated: true)));
        }
        _menu.Items.Add(Item(L.T("Settings…"), () => { _showSettings(); return Task.CompletedTask; }));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(Item(L.T("Exit"), () => { _exit(); return Task.CompletedTask; }));
        _menu.ResumeLayout();
    }

    private ToolStripMenuItem BuildEqualizerMenu(EqualizerState eq)
    {
        var current = eq.PresetId == VSeries.CustomPresetId ? L.T("Custom") : VSeries.FindPreset(eq.PresetId)?.Name ?? $"#{eq.PresetId}";
        var menu = new ToolStripMenuItem($"{L.T("Equalizer")}: {current}");
        foreach (var preset in VSeries.Presets)
        {
            var id = preset.Id;
            menu.DropDownItems.Add(Check(preset.Name, eq.PresetId == id, () => _manager.RunAsync(s => s.SetEqualizerAsync(id, null))));
        }
        menu.DropDownItems.Add(new ToolStripSeparator());
        menu.DropDownItems.Add(Check(L.T("Custom"), eq.PresetId == VSeries.CustomPresetId,
            () => _manager.RunAsync(s => s.SetEqualizerAsync(VSeries.CustomPresetId, Config.Current.LastCustomEq ?? new short[8]))));
        foreach (var (name, bands) in Config.Current.CustomEqProfiles)
        {
            var copy = bands;
            menu.DropDownItems.Add(Item($"{L.T("Custom")}: {name}", () =>
            {
                Config.Update(cfg => cfg.LastCustomEq = copy);
                return _manager.RunAsync(s => s.SetEqualizerAsync(VSeries.CustomPresetId, copy));
            }));
        }
        return menu;
    }

    private ToolStripMenuItem BuildDualMenu(DeviceState state)
    {
        var menu = new ToolStripMenuItem(L.T("Multipoint"));
        bool enabled = state.DualConnectionsEnabled == true;
        menu.DropDownItems.Add(Check(L.T("Multipoint connection"), enabled, () => _manager.RunAsync(s => s.SetDualConnectionsAsync(!enabled))));
        if (enabled && state.DualDevices.Count > 0)
        {
            menu.DropDownItems.Add(new ToolStripSeparator());
            foreach (var device in state.DualDevices)
            {
                var d = device;
                var label = string.IsNullOrEmpty(d.Name) ? d.MacString : d.Name;
                menu.DropDownItems.Add(Check(label, d.Connected, () => _manager.RunAsync(s =>
                    d.Connected ? s.DualDisconnectAsync(d.Mac) : s.DualConnectAsync(d.Mac))));
            }
        }
        return menu;
    }

    public static (byte Mode, string Label)[] SoundModeNames() =>
    [
        (SoundModesState.NoiseCanceling, L.T("Noise canceling")),
        (SoundModesState.Transparency, L.T("Transparency")),
        (SoundModesState.Normal, L.T("Normal mode")),
    ];

    private static ToolStripMenuItem Disabled(string text) => new(text) { Enabled = false };

    private static ToolStripMenuItem Item(string text, Func<Task> action)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += async (_, _) =>
        {
            try { await action(); }
            catch (Exception e) { Log.Warn("Tray action failed: " + e.Message); }
        };
        return item;
    }

    private static ToolStripMenuItem Check(string text, bool isChecked, Func<Task> action)
    {
        var item = Item(text, action);
        item.Checked = isChecked;
        return item;
    }

    public void Dispose()
    {
        _manager.Changed -= Refresh;
        _manager.Connected -= OnConnected;
        Config.Changed -= Refresh;
        foreach (var icon in _batteryIcons.Values)
        {
            icon.Visible = false;
            icon.Dispose();
        }
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
        _currentIcon?.Dispose();
    }
}
