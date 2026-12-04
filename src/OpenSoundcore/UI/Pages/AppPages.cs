using System.Diagnostics;
using System.Text;
using OpenSoundcore.Bluetooth;
using OpenSoundcore.Protocol;
using OpenSoundcore.Services;
using OpenSoundcore.UI.Controls;

namespace OpenSoundcore.UI.Pages;

// ====================================================================== Interface

public sealed class InterfacePage : PageBase
{
    private readonly ComboBox _language, _theme, _trayColor, _leftClick;
    private readonly CheckBox _autostart, _minimize, _showEq, _showDual, _batteryBar, _notifyConnect, _notifyLow;
    private readonly NumericUpDown _threshold;

    public override string Title => L.T("Interface");

    public InterfacePage(AppServices app) : base(app)
    {
        AddHeader(L.T("General"));
        _autostart = AddCheck(L.T("Launch at Windows startup"), v =>
        {
            try { Autostart.Set(v); }
            catch (Exception e) { (FindForm() as MainForm)?.ShowError(e.Message); }
        });
        _minimize = AddCheck(L.T("Minimize to the system tray instead of closing"), v => Config.Update(c => c.MinimizeToTray = v));

        _language = AddRow(L.T("Language:"), MakeCombo(200));
        _language.Items.Add(new ComboItem<string>(L.T("System"), "auto"));
        _language.Items.Add(new ComboItem<string>("Русский", "ru"));
        _language.Items.Add(new ComboItem<string>("English", "en"));
        _language.SelectionChangeCommitted += (_, _) => Config.Update(c => c.Language = SelectedTag<string>(_language) ?? "auto");

        _theme = AddRow(L.T("Theme:"), MakeCombo(200));
        _theme.Items.Add(new ComboItem<string>(L.T("System"), "system"));
        _theme.Items.Add(new ComboItem<string>(L.T("Light"), "light"));
        _theme.Items.Add(new ComboItem<string>(L.T("Dark"), "dark"));
        _theme.SelectionChangeCommitted += (_, _) => Config.Update(c => c.Theme = SelectedTag<string>(_theme) ?? "system");
        AddNote(L.T("Language and theme changes are applied after restarting the application."));

        AddHeader(L.T("Tray icon"));
        _trayColor = AddRow(L.T("Icon color:"), MakeCombo(200));
        _trayColor.Items.Add(new ComboItem<string>(L.T("Automatic"), "auto"));
        _trayColor.Items.Add(new ComboItem<string>(L.T("Light (for dark taskbar)"), "dark"));
        _trayColor.Items.Add(new ComboItem<string>(L.T("Dark (for light taskbar)"), "light"));
        _trayColor.SelectionChangeCommitted += (_, _) => Config.Update(c => c.TrayIconColor = SelectedTag<string>(_trayColor) ?? "auto");

        _leftClick = AddRow(L.T("Left click:"), MakeCombo(280));
        _leftClick.Items.Add(new ComboItem<string>(L.T("Open settings"), "settings"));
        _leftClick.Items.Add(new ComboItem<string>(L.T("Show menu"), "menu"));
        foreach (var id in new[] { "next_mode", "next_eq", "toggle_gaming_mode", "toggle_connect" })
            if (App.Actions.Find(id) is { } a) _leftClick.Items.Add(new ComboItem<string>(a.Title, a.Id));
        _leftClick.Items.Add(new ComboItem<string>(L.T("Do nothing"), "none"));
        _leftClick.SelectionChangeCommitted += (_, _) => Config.Update(c => c.TrayLeftClick = SelectedTag<string>(_leftClick) ?? "settings");

        _batteryBar = AddCheck(L.T("Show battery level bar on the tray icon"), v => Config.Update(c => c.TrayShowBatteryBar = v));
        _showEq = AddCheck(L.T("Show equalizer presets in the tray menu"), v => Config.Update(c => c.TrayShowEqualizer = v));
        _showDual = AddCheck(L.T("Show multipoint devices in the tray menu"), v => Config.Update(c => c.TrayShowDualConnect = v));

        AddHeader(L.T("Notifications"));
        _notifyConnect = AddCheck(L.T("Show battery levels when the headphones connect"), v => Config.Update(c => c.NotifyOnConnect = v));
        _notifyLow = AddCheck(L.T("Warn about low battery"), v => Config.Update(c => c.NotifyLowBattery = v));
        _threshold = AddRow(L.T("Low battery threshold, %:"), new NumericUpDown { Minimum = 10, Maximum = 50, Increment = 10, Width = S(80) });
        _threshold.ValueChanged += (_, _) => { if (!Updating) Config.Update(c => c.LowBatteryThreshold = (int)_threshold.Value); };
        AddButtons(MakeButton(L.T("Test notification"), () => App.Notify("OpenSoundcore", L.F("Low battery: {0}%", 20))));
    }

    public override void RefreshPage()
    {
        var c = Config.Current;
        Updating = true;
        _autostart.Checked = Autostart.IsEnabled;
        _minimize.Checked = c.MinimizeToTray;
        SelectByTag(_language, c.Language);
        SelectByTag(_theme, c.Theme);
        SelectByTag(_trayColor, c.TrayIconColor);
        SelectByTag(_leftClick, c.TrayLeftClick);
        _batteryBar.Checked = c.TrayShowBatteryBar;
        _showEq.Checked = c.TrayShowEqualizer;
        _showDual.Checked = c.TrayShowDualConnect;
        _notifyConnect.Checked = c.NotifyOnConnect;
        _notifyLow.Checked = c.NotifyLowBattery;
        _threshold.Value = Math.Clamp(c.LowBatteryThreshold, 10, 50);
        Updating = false;
    }
}

// ====================================================================== Tray battery

public sealed class TrayBatteryPage : PageBase
{
    private readonly CheckBox _enabled, _left, _right, _case, _transparent, _bold;
    private readonly ColorButton _text, _back;
    private readonly TrackBar _size;
    private readonly PictureBox _preview;

    public override string Title => L.T("Tray battery");

    public TrayBatteryPage(AppServices app) : base(app)
    {
        AddHeader(L.T("Battery percentages in the tray"));
        AddNote(L.T("Shows each earbud's battery level as a separate number in the notification area. Windows may place new icons in the hidden icons (^) menu first."));
        _enabled = AddCheck(L.T("Show battery percentages in the system tray"), v => Config.Update(c => c.TrayBatteryIcons = v));
        _left = AddCheck(L.T("Left earbud"), v => Config.Update(c => c.TrayBatteryLeft = v));
        _right = AddCheck(L.T("Right earbud"), v => Config.Update(c => c.TrayBatteryRight = v));
        _case = AddCheck(L.T("Charging case (if reported)"), v => Config.Update(c => c.TrayBatteryCase = v));

        AddHeader(L.T("Appearance"));
        _text = AddRow(L.T("Text color:"), new ColorButton());
        _text.ColorChanged += (_, _) => Config.Update(c => c.TrayBatteryTextColor = IconFactory.ToHtml(_text.Color));
        _back = AddRow(L.T("Background color:"), new ColorButton());
        _back.ColorChanged += (_, _) => Config.Update(c => c.TrayBatteryBackColor = IconFactory.ToHtml(_back.Color));
        _transparent = AddCheck(L.T("Transparent background"), v => Config.Update(c => c.TrayBatteryTransparent = v));
        _bold = AddCheck(L.T("Bold font"), v => Config.Update(c => c.TrayBatteryBold = v));
        _size = AddRow(L.T("Text size:"), new TrackBar { Minimum = 50, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Width = S(240) });
        _size.ValueChanged += (_, _) => { if (!Updating) Config.Update(c => c.TrayBatteryTextSize = _size.Value); };
        _preview = AddRow(L.T("Preview:"), new PictureBox { Width = LogicalToDeviceUnits(160), Height = LogicalToDeviceUnits(44), BackColor = Theme.Surface });
        _preview.Paint += PaintPreview;
        Config.Changed += OnConfigChanged;
        Disposed += (_, _) => Config.Changed -= OnConfigChanged;
    }

    private void OnConfigChanged()
    {
        if (Visible) _preview.Invalidate();
    }

    private void PaintPreview(object? sender, PaintEventArgs e)
    {
        int x = LogicalToDeviceUnits(8);
        foreach (var value in new[] { 85, 60, 100 })
        {
            using var icon = IconFactory.NumberIcon(value);
            int size = LogicalToDeviceUnits(32);
            e.Graphics.DrawIcon(icon, new Rectangle(x, (_preview.Height - size) / 2, size, size));
            x += size + LogicalToDeviceUnits(12);
        }
    }

    public override void RefreshPage()
    {
        var c = Config.Current;
        Updating = true;
        _enabled.Checked = c.TrayBatteryIcons;
        _left.Checked = c.TrayBatteryLeft;
        _right.Checked = c.TrayBatteryRight;
        _case.Checked = c.TrayBatteryCase;
        _text.Color = IconFactory.ParseColor(c.TrayBatteryTextColor, Color.White);
        _back.Color = IconFactory.ParseColor(c.TrayBatteryBackColor, Theme.Accent);
        _transparent.Checked = c.TrayBatteryTransparent;
        _bold.Checked = c.TrayBatteryBold;
        _size.Value = Math.Clamp(c.TrayBatteryTextSize, 50, 100);
        Updating = false;
        _preview.Invalidate();
    }
}

// ====================================================================== Hotkeys

public sealed class HotkeysPage : PageBase
{
    private readonly CheckBox _enabled;
    private readonly Dictionary<string, HotkeyBox> _boxes = new();
    private readonly Label _status;

    public override string Title => L.T("Keyboard shortcuts");

    public HotkeysPage(AppServices app) : base(app)
    {
        AddHeader(L.T("Global keyboard shortcuts"));
        AddNote(L.T("Shortcuts work system-wide, even when the window is hidden. Click a field and press a key combination; Esc or Backspace clears it."));
        _enabled = AddCheck(L.T("Enable global keyboard shortcuts"), v =>
        {
            Config.Update(c => c.HotkeysEnabled = v);
            ApplyHotkeys();
        });
        foreach (var action in App.Actions.All)
        {
            var box = AddRow(action.Title, new HotkeyBox { Width = S(220) });
            var id = action.Id;
            box.HotkeyChanged += (_, _) =>
            {
                Config.Update(c =>
                {
                    if (box.Hotkey == null) c.Hotkeys.Remove(id);
                    else c.Hotkeys[id] = box.Hotkey.ToString();
                });
                ApplyHotkeys();
            };
            _boxes[id] = box;
        }
        _status = AddNote("");
    }

    private void ApplyHotkeys()
    {
        var failed = App.Hotkeys.Apply();
        _status.ForeColor = failed.Count > 0 ? Theme.Bad : Theme.SubtleText;
        _status.Text = failed.Count > 0
            ? L.T("These shortcuts are already used by another program: ") + string.Join(", ", failed.Select(f => App.Actions.Find(f)?.Title ?? f))
            : "";
    }

    public override void RefreshPage()
    {
        Updating = true;
        _enabled.Checked = Config.Current.HotkeysEnabled;
        foreach (var (id, box) in _boxes)
            box.Hotkey = Config.Current.Hotkeys.TryGetValue(id, out var text) ? Hotkey.Parse(text) : null;
        Updating = false;
    }
}

// ====================================================================== Remote control

public sealed class RemotePage : PageBase
{
    private readonly CheckBox _enabled, _lan;
    private readonly NumericUpDown _port;
    private readonly TextBox _secret;
    private readonly Label _status;
    private readonly LinkLabel _link;

    public override string Title => L.T("Remote control");

    public RemotePage(AppServices app) : base(app)
    {
        AddHeader(L.T("HTTP remote control"));
        AddNote(L.T("A small built-in web server for scripts, Stream Deck, smart home, etc. Every action from the keyboard shortcuts list is available as GET /<action>, the state as GET /state, the list of actions as GET /list_shortcuts."));
        _enabled = AddCheck(L.T("Enable HTTP server"), v => { Config.Update(c => c.HttpEnabled = v); Apply(); });
        _port = AddRow(L.T("Port:"), new NumericUpDown { Minimum = 1024, Maximum = 65535, Width = S(100) });
        _port.ValueChanged += (_, _) => { if (!Updating) { Config.Update(c => c.HttpPort = (int)_port.Value); Apply(); } };
        _lan = AddCheck(L.T("Allow access from other devices in the local network"), v => { Config.Update(c => c.HttpAllowLan = v); Apply(); });
        _secret = AddRow(L.T("Secret (optional):"), new TextBox { Width = S(220) });
        _secret.Leave += (_, _) => { Config.Update(c => c.HttpSecret = string.IsNullOrWhiteSpace(_secret.Text) ? null : _secret.Text.Trim()); Apply(); };
        AddNote(L.T("If a secret is set, send it as the X-Secret header or as ?secret=... in the URL."));
        _status = AddNote("");
        _link = new LinkLabel { AutoSize = true, LinkColor = Theme.Accent, Margin = new Padding(0, 4, 0, 4) };
        _link.LinkClicked += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(_link.Text) { UseShellExecute = true }); }
            catch (Exception e) { Log.Warn(e.Message); }
        };
        AddFull(_link);
    }

    private void Apply()
    {
        App.Http.Apply();
        RefreshPage();
    }

    public override void RefreshPage()
    {
        var c = Config.Current;
        Updating = true;
        _enabled.Checked = c.HttpEnabled;
        _port.Value = Math.Clamp(c.HttpPort, 1024, 65535);
        _lan.Checked = c.HttpAllowLan;
        if (!_secret.Focused) _secret.Text = c.HttpSecret ?? "";
        Updating = false;
        var url = $"http://localhost:{c.HttpPort}/" + (string.IsNullOrEmpty(c.HttpSecret) ? "" : "?secret=" + Uri.EscapeDataString(c.HttpSecret));
        _link.Text = url;
        _link.Visible = App.Http.IsRunning;
        _status.ForeColor = App.Http.Error != null ? Theme.Bad : Theme.SubtleText;
        _status.Text = App.Http.Error != null ? L.T("Server error: ") + App.Http.Error
            : App.Http.IsRunning ? L.T("Server is running.") : L.T("Server is stopped.");
    }
}

// ====================================================================== Diagnostics

public sealed class DiagnosticsPage : PageBase
{
    private readonly ComboBox _profile, _scale;
    private readonly TextBox _stateBox;
    private readonly TextBox _log;
    private readonly TextBox _command, _body;
    private readonly Label _sendResult;
    private readonly System.Windows.Forms.Timer _logTimer = new() { Interval = 500 };
    private int _logVersion, _shownVersion = -1;

    public override string Title => L.T("Diagnostics");

    public DiagnosticsPage(AppServices app) : base(app)
    {
        AddHeader(L.T("Protocol"));
        _profile = AddRow(L.T("Device profile:"), MakeCombo(320));
        _profile.Items.Add(new ComboItem<string>(L.T("Automatic (V-series: V20i / V40i)"), "auto"));
        _profile.Items.Add(new ComboItem<string>(L.T("Generic (battery and firmware only)"), "generic"));
        _profile.SelectionChangeCommitted += (_, _) => { Config.Update(c => c.Profile = SelectedTag<string>(_profile) ?? "auto"); _ = Manager.ReconnectAsync().ContinueWith(_ => { }); };
        _scale = AddRow(L.T("Battery scale:"), MakeCombo(320));
        _scale.Items.Add(new ComboItem<BatteryScale>(L.T("0–9 (V20i / V40i)"), BatteryScale.ZeroToNine));
        _scale.Items.Add(new ComboItem<BatteryScale>("0–5", BatteryScale.ZeroToFive));
        _scale.Items.Add(new ComboItem<BatteryScale>("0–10", BatteryScale.ZeroToTen));
        _scale.Items.Add(new ComboItem<BatteryScale>("0–100 %", BatteryScale.Percent));
        _scale.SelectionChangeCommitted += (_, _) => { Config.Update(c => c.BatteryScale = SelectedTag<BatteryScale>(_scale)); RunDevice(s => s.RefreshAsync()); };

        AddHeader(L.T("Decoded state"));
        _stateBox = MakeMono(170);
        AddFull(_stateBox);
        AddButtons(
            MakeButton(L.T("Refresh state"), () => RunDevice(s => s.RefreshAsync())),
            MakeButton(L.T("Save report…"), SaveReport),
            MakeButton(L.T("Open log folder"), () => Process.Start(new ProcessStartInfo(AppPaths.DataDir) { UseShellExecute = true })),
            MakeButton(L.T("Check audio connection control"), CheckAudioFilters));

        AddHeader(L.T("Packet log"));
        _log = MakeMono(220);
        AddFull(_log);
        AddButtons(
            MakeButton(L.T("Clear"), () => { PacketLog.Clear(); _logVersion++; }),
            MakeButton(L.T("Copy"), () => Clipboard.SetText(string.Join(Environment.NewLine, PacketLog.Snapshot().Select(p => p.ToString())) + " ")));

        AddHeader(L.T("Send a raw packet"));
        AddNote(L.T("For experiments only: unknown commands may change device settings. Command and body are hex bytes, e.g. 01 01."));
        _command = AddRow(L.T("Command:"), new TextBox { Width = S(100), Text = "01 01", Font = new Font("Consolas", 10f) });
        _body = AddRow(L.T("Body:"), new TextBox { Width = S(360), Font = new Font("Consolas", 10f) });
        AddButtons(MakeButton(L.T("Send"), async () => await SendRawAsync()));
        _sendResult = AddNote("");

        PacketLog.Added += OnPacketAdded;
        _logTimer.Tick += (_, _) => UpdateLog();
        _logTimer.Start();
        Disposed += (_, _) =>
        {
            PacketLog.Added -= OnPacketAdded;
            _logTimer.Dispose();
        };
    }

    private TextBox MakeMono(int height) => new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, Dock = DockStyle.Fill,
        Height = LogicalToDeviceUnits(height), Font = new Font("Consolas", 9f), BackColor = Theme.Surface, ForeColor = Theme.Text,
        Margin = new Padding(0, 4, 0, 4),
    };

    private void OnPacketAdded(PacketLogEntry entry) => Interlocked.Increment(ref _logVersion);

    private void UpdateLog()
    {
        if (!Visible || _shownVersion == _logVersion) return;
        _shownVersion = _logVersion;
        var lines = PacketLog.Snapshot().TakeLast(300).Select(p => p.ToString());
        _log.Text = string.Join(Environment.NewLine, lines);
        _log.SelectionStart = _log.Text.LastIndexOf('\n') + 1;
        _log.ScrollToCaret();
    }

    private async Task SendRawAsync()
    {
        if (!Command.TryParse(_command.Text, out var command))
        {
            _sendResult.Text = L.T("Invalid command (expected 2 hex bytes).");
            return;
        }
        var body = string.IsNullOrWhiteSpace(_body.Text) ? [] : Hex.TryParse(_body.Text);
        if (body == null)
        {
            _sendResult.Text = L.T("Invalid body.");
            return;
        }
        var session = Manager.Session;
        if (session == null)
        {
            _sendResult.Text = L.T("The headphones are not connected.");
            return;
        }
        try
        {
            var reply = await session.SendCustomAsync(command, body, expectResponse: true);
            _sendResult.Text = reply == null ? L.T("The device rejected the command.") : L.T("Answer: ") + Hex.Format(reply.Body);
        }
        catch (Exception e)
        {
            _sendResult.Text = e.Message;
        }
    }

    private void CheckAudioFilters()
    {
        if (Manager.DeviceAddress is not { } address) return;
        var filters = BtAudioControl.FindFilters(address, Manager.DeviceName);
        MessageBox.Show(FindForm(), filters.Count == 0
                ? L.T("No Bluetooth audio endpoints found for this device. Connect / disconnect from the tray will only open/close the control channel.")
                : L.T("Bluetooth audio endpoints found, connect / disconnect will work:") + Environment.NewLine + string.Join(Environment.NewLine, filters),
            "OpenSoundcore");
    }

    private string BuildStateText()
    {
        var s = State;
        if (s == null) return L.T("The headphones are not connected.");
        var sb = new StringBuilder();
        sb.AppendLine($"Profile: {s.ProfileName}   Model: {s.ModelId}   Serial: {s.Serial}");
        sb.AppendLine($"Firmware: {s.FirmwareLeft} / {s.FirmwareRight}   TWS connected: {s.TwsConnected}   Host: {(s.HostDevice == 0 ? "left" : "right")}");
        sb.AppendLine($"Battery: L {s.Left?.Percent}% (raw {s.Left?.Raw}, charging {s.Left?.Charging})  R {s.Right?.Percent}% (raw {s.Right?.Raw}, charging {s.Right?.Charging})  Case {s.Case?.Percent}");
        if (s.Equalizer is { } eq)
            sb.AppendLine($"EQ: preset 0x{eq.PresetId:X4} ({Names.Preset(eq.PresetId)})  ch1 [{Join(eq.Channel1)}]  ch2 [{Join(eq.Channel2)}]");
        if (s.Buttons != null)
            sb.AppendLine("Buttons: " + string.Join("  ", s.Buttons.Select(b => $"{b.Kind}/{b.Side}={b.Raw:X2}")));
        sb.AppendLine($"Voice prompt: {s.VoicePrompt}  Gaming: {s.GamingMode}{(VSeries.GamingModeInverted(s.ModelId) ? " (inverted byte)" : "")}  Balance: {s.VolumeBalance}  Auto-off: {s.AutoPowerOff?.Enabled}/{s.AutoPowerOff?.Index}");
        sb.AppendLine($"Multipoint: {s.DualConnectionsEnabled}  devices: {string.Join("; ", s.DualDevices.Select(d => $"{d.Name} {d.MacString} {(d.Connected ? "+" : "-")}"))}");
        sb.AppendLine($"Sound modes: {(s.SoundModes == null ? "not supported" : Hex.Format(s.SoundModes.ToBytes()))}  Lights: {(s.Lights == null ? "none" : $"{s.Lights.Enabled} {s.Lights.Mode}")}");
        foreach (var note in s.ParseNotes) sb.AppendLine("NOTE: " + note);
        if (s.RawState != null) sb.AppendLine("Raw state (01 01): " + Hex.Format(s.RawState));
        return sb.ToString();
    }

    private static string Join(short[]? values) => values == null ? "none" : string.Join(" ", values);

    private void SaveReport()
    {
        using var dialog = new SaveFileDialog
        {
            FileName = $"OpenSoundcore-report-{DateTime.Now:yyyyMMdd-HHmmss}.txt",
            Filter = "Text|*.txt",
        };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
        var sb = new StringBuilder();
        sb.AppendLine($"OpenSoundcore {Application.ProductVersion}  {Environment.OSVersion}");
        sb.AppendLine($"Device: {Manager.DeviceName}  Status: {Manager.Status}");
        sb.AppendLine();
        sb.AppendLine(BuildStateText());
        sb.AppendLine("--- packets ---");
        foreach (var p in PacketLog.Snapshot()) sb.AppendLine(p.ToString());
        sb.AppendLine("--- log ---");
        foreach (var line in Log.GetTail()) sb.AppendLine(line);
        File.WriteAllText(dialog.FileName, sb.ToString(), Encoding.UTF8);
    }

    public override void RefreshPage()
    {
        Updating = true;
        SelectByTag(_profile, Config.Current.Profile == "generic" ? "generic" : "auto");
        SelectByTag(_scale, Config.Current.BatteryScale);
        Updating = false;
        _stateBox.Text = BuildStateText();
        _shownVersion = -1;
        UpdateLog();
    }
}

// ====================================================================== About

public sealed class AboutPage : PageBase
{
    public override string Title => L.T("About");

    public AboutPage(AppServices app) : base(app)
    {
        var title = AddHeader("OpenSoundcore " + Application.ProductVersion.Split('+')[0]);
        title.Font = new Font(Font.FontFamily, Font.Size * 1.6f, FontStyle.Bold);
        AddNote(L.T("Desktop control center for Soundcore headphones: battery, equalizer, touch controls, multipoint, tray menu, keyboard shortcuts and HTTP remote control."));
        AddNote(L.T("The Soundcore protocol implementation is based on OpenSCQ30 by Kyle Scheuing (GPL-3.0-or-later). The application concept follows OpenFreebuds by MelianMiko."));
        AddNote(L.T("This program is free software distributed under the GNU General Public License v3 or later. It is not affiliated with Anker / Soundcore."));
        AddLink("OpenSCQ30", "https://github.com/Oppzippy/OpenSCQ30");
        AddLink("OpenFreebuds", "https://github.com/melianmiko/OpenFreebuds");
        AddNote(L.T("Settings and logs: ") + AppPaths.DataDir);
        AddButtons(MakeButton(L.T("Open data folder"), () => Process.Start(new ProcessStartInfo(AppPaths.DataDir) { UseShellExecute = true })));
    }

    private void AddLink(string text, string url)
    {
        var link = new LinkLabel { Text = $"{text}: {url}", AutoSize = true, LinkColor = Theme.Accent, Margin = new Padding(0, 2, 0, 2) };
        link.LinkClicked += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception e) { Log.Warn(e.Message); }
        };
        AddFull(link);
    }
}
