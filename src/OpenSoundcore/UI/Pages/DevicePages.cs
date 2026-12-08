using OpenSoundcore.Bluetooth;
using OpenSoundcore.Protocol;
using OpenSoundcore.Services;
using OpenSoundcore.UI.Controls;

namespace OpenSoundcore.UI.Pages;

internal static class Names
{
    public static string Action(string key) => key switch
    {
        "VolumeUp" => L.T("Volume up"),
        "VolumeDown" => L.T("Volume down"),
        "PreviousSong" => L.T("Previous track"),
        "NextSong" => L.T("Next track"),
        "VoiceAssistant" => L.T("Voice assistant"),
        "PlayPause" => L.T("Play / pause"),
        "Lights" => L.T("Lights on / off"),
        _ => key,
    };

    public static string Press(PressKind kind) => kind switch
    {
        PressKind.Single => L.T("Single tap"),
        PressKind.Double => L.T("Double tap"),
        PressKind.Triple => L.T("Triple tap"),
        _ => L.T("Long press"),
    };

    public static string Preset(ushort id) =>
        id == VSeries.CustomPresetId ? L.T("Custom") : VSeries.FindPreset(id)?.Name ?? $"#{id}";

    public static string Battery(BatteryInfo? b) =>
        b == null ? "—" : $"{b.Percent}%" + (b.Charging == true ? $" ({L.T("charging")})" : "");
}

// ====================================================================== Overview

public sealed class OverviewPage : PageBase
{
    private readonly ComboBox _devices;
    private readonly CheckBox _autoConnect;
    private readonly Label _info;
    private readonly Label _notes;
    private List<PairedDevice> _paired = new();
    private bool _loading;

    public override string Title => L.T("Overview");

    public OverviewPage(AppServices app) : base(app)
    {
        AddHeader(L.T("Headphones"));
        AddNote(L.T("Pick your Soundcore headphones from the list of paired Bluetooth devices. Pair them in Windows settings first if they are not listed."));
        _devices = AddRow(L.T("Device:"), MakeCombo(360));
        _devices.SelectionChangeCommitted += async (_, _) => await OnDevicePickedAsync();
        AddButtons(
            MakeButton(L.T("Refresh list"), () => _ = LoadDevicesAsync()),
            MakeButton(L.T("Reconnect"), () => _ = ReconnectAsync()),
            MakeButton(L.T("Bluetooth settings"), () => OpenUri("ms-settings:bluetooth")),
            MakeButton(L.T("Forget device"), () => _ = Manager.ForgetDeviceAsync()));
        _autoConnect = AddCheck(L.T("Connect automatically when the headphones connect to this PC"),
            v => Config.Update(c => c.AutoConnect = v));

        AddHeader(L.T("Information"));
        _info = new Label { AutoSize = true, ForeColor = Theme.Text, Font = new Font("Segoe UI", 10f), Margin = new Padding(0, 4, 0, 4) };
        AddFull(_info);
        _notes = AddNote("");
        _ = LoadDevicesAsync();
    }

    private async Task LoadDevicesAsync()
    {
        if (_loading) return;
        _loading = true;
        try
        {
            _paired = Manager.IsDemo ? new List<PairedDevice>() : await BluetoothDirectory.GetPairedDevicesAsync();
        }
        catch (Exception e)
        {
            Log.Warn("Failed to list Bluetooth devices: " + e.Message);
            _paired = new List<PairedDevice>();
        }
        finally
        {
            _loading = false;
        }
        Updating = true;
        _devices.Items.Clear();
        var current = Manager.DeviceAddress;
        foreach (var d in _paired)
        {
            var label = $"{d.Name}  ({d.AddressString})" + (d.Connected ? $" — {L.T("connected")}" : "");
            _devices.Items.Add(new ComboItem<ulong>(label, d.Address));
        }
        if (Manager.IsDemo) _devices.Items.Add(new ComboItem<ulong>(Manager.DeviceName, Manager.DeviceAddress ?? 0));
        if (current != null) SelectByTag(_devices, current.Value);
        Updating = false;
    }

    private async Task OnDevicePickedAsync()
    {
        if (Updating || Manager.IsDemo) return;
        var address = SelectedTag<ulong>(_devices);
        var device = _paired.FirstOrDefault(d => d.Address == address);
        if (device == null || device.Address == Manager.DeviceAddress) return;
        if (!device.LooksLikeSoundcore)
        {
            var answer = MessageBox.Show(FindForm(),
                L.F("\"{0}\" does not look like a Soundcore device. Use it anyway?", device.Name),
                "OpenSoundcore", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer != DialogResult.Yes)
            {
                if (Manager.DeviceAddress is { } cur) SelectByTag(_devices, cur);
                return;
            }
        }
        await Manager.SelectDeviceAsync(device);
    }

    private async Task ReconnectAsync()
    {
        try { await Manager.ReconnectAsync(); }
        catch (Exception e) { (FindForm() as MainForm)?.ShowError(e.Message); }
    }

    private static void OpenUri(string uri)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch (Exception e) { Log.Warn("Failed to open " + uri + ": " + e.Message); }
    }

    public override void RefreshPage()
    {
        Updating = true;
        _autoConnect.Checked = Config.Current.AutoConnect;
        if (Manager.DeviceAddress is { } address && _devices.Items.Count > 0) SelectByTag(_devices, address);
        Updating = false;

        var s = State;
        if (s == null || !Manager.IsConnected)
        {
            _info.Text = Manager.Status switch
            {
                ConnectionStatus.NoDevice => L.T("No device selected."),
                ConnectionStatus.Connecting => L.T("Connecting…"),
                _ => L.T("The headphones are not connected. Take them out of the case or press Connect."),
            };
            _notes.Text = "";
            return;
        }

        var lines = new List<string>
        {
            $"{L.T("Model")}: {ModelName(s.ModelId)}",
            $"{L.T("Left earbud")}: {Names.Battery(s.Left)}",
            $"{L.T("Right earbud")}: {Names.Battery(s.Right)}",
        };
        if (s.Case != null) lines.Add($"{L.T("Charging case")}: {Names.Battery(s.Case)}");
        lines.Add($"{L.T("Firmware")}: {s.FirmwareLeft ?? "—"} / {s.FirmwareRight ?? "—"}");
        lines.Add($"{L.T("Serial number")}: {s.Serial ?? "—"}");
        if (Manager.DeviceAddress is { } addr) lines.Add($"{L.T("Bluetooth address")}: {PairedDevice.FormatAddress(addr)}");
        lines.Add($"{L.T("Both earbuds connected")}: {(s.TwsConnected ? L.T("yes") : L.T("no"))} · {L.T("main earbud")}: {(s.HostDevice == 0 ? L.T("left") : L.T("right"))}");
        lines.Add($"{L.T("Noise canceling modes")}: {(s.SoundModes != null ? L.T("supported") : L.T("not supported by this model"))}");
        _info.Text = string.Join(Environment.NewLine, lines);
        _notes.Text = s.ParseNotes.Count == 0 ? "" :
            L.T("Some data could not be decoded. Please send a report from the Diagnostics page.") + Environment.NewLine +
            string.Join(Environment.NewLine, s.ParseNotes);
    }

    private static string ModelName(string? id) => id switch
    {
        "A3878" => "soundcore V40i (A3878)",
        "A3876" => "soundcore V20i (A3876)",
        null => "—",
        _ => id,
    };
}

// ====================================================================== Sound

public sealed class SoundPage : PageBase
{
    private readonly Label _modesHeader;
    private readonly FlowLayoutPanel _modes;
    private readonly RadioButton[] _modeButtons;
    private readonly ComboBox _preset;
    private readonly EqualizerGraph _graph;
    private readonly ComboBox _profiles;
    private readonly Label _balanceHeader;
    private readonly TrackBar _balance;
    private readonly Label _balanceValue;
    private readonly System.Windows.Forms.Timer _eqDebounce = new() { Interval = 350 };
    private readonly System.Windows.Forms.Timer _balanceDebounce = new() { Interval = 300 };
    private Control[] _balanceRow = [];

    public override string Title => L.T("Sound");
    public override bool NeedsConnection => true;

    public SoundPage(AppServices app) : base(app)
    {
        _modesHeader = AddHeader(L.T("Noise canceling"));
        _modes = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Window, Margin = new Padding(0, 0, 0, 4) };
        _modeButtons = TrayController.SoundModeNames().Select(m =>
        {
            var rb = new RadioButton { Text = m.Label, AutoSize = true, Tag = m.Mode, ForeColor = Theme.Text, Margin = new Padding(0, 0, 18, 0) };
            rb.CheckedChanged += (_, _) =>
            {
                if (!Updating && rb.Checked) RunDevice(s => s.SetAmbientModeAsync((byte)rb.Tag!));
            };
            _modes.Controls.Add(rb);
            return rb;
        }).ToArray();
        AddFull(_modes);

        AddHeader(L.T("Equalizer"));
        _preset = AddRow(L.T("Preset:"), MakeCombo(300));
        foreach (var p in VSeries.Presets) _preset.Items.Add(new ComboItem<ushort>(p.Name, p.Id));
        _preset.Items.Add(new ComboItem<ushort>(L.T("Custom"), VSeries.CustomPresetId));
        _preset.SelectionChangeCommitted += (_, _) => OnPresetPicked();

        _graph = new EqualizerGraph { Dock = DockStyle.Fill, Height = LogicalToDeviceUnits(250), Margin = new Padding(0, 8, 0, 4), Font = Font };
        _graph.ValuesChanged += (_, _) => OnGraphEdited();
        AddFull(_graph);
        AddNote(L.T("Drag the points to build your own curve (±6 dB). Mouse wheel changes a band by 0.5 dB (Shift: 0.1 dB), double-click resets it."));

        _profiles = MakeCombo(220);
        var profileRow = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Window, Margin = new Padding(0, 4, 0, 4) };
        profileRow.Controls.Add(new Label { Text = L.T("My curves:"), AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, 7, 8, 0) });
        profileRow.Controls.Add(_profiles);
        foreach (var b in new[]
                 {
                     MakeButton(L.T("Load"), LoadProfile), MakeButton(L.T("Save as…"), SaveProfile),
                     MakeButton(L.T("Delete"), DeleteProfile), MakeButton(L.T("Flat"), () => ApplyCustom(new short[8])),
                 })
        {
            b.Margin = new Padding(6, 0, 0, 0);
            profileRow.Controls.Add(b);
        }
        AddFull(profileRow);

        _balanceHeader = AddHeader(L.T("Volume balance"));
        _balance = new TrackBar { Minimum = -6, Maximum = 6, TickFrequency = 1, Width = S(320), LargeChange = 1, SmallChange = 1 };
        _balanceValue = new Label { AutoSize = true, ForeColor = Theme.SubtleText, Margin = new Padding(8, 10, 0, 0) };
        var balanceRow = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Window };
        balanceRow.Controls.Add(new Label { Text = L.T("Left"), AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, 10, 4, 0) });
        balanceRow.Controls.Add(_balance);
        balanceRow.Controls.Add(new Label { Text = L.T("Right"), AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(4, 10, 0, 0) });
        balanceRow.Controls.Add(_balanceValue);
        AddFull(balanceRow);
        _balanceRow = [_balanceHeader, balanceRow];
        _balance.ValueChanged += (_, _) =>
        {
            UpdateBalanceLabel();
            if (Updating) return;
            _balanceDebounce.Stop();
            _balanceDebounce.Start();
        };
        _balanceDebounce.Tick += (_, _) =>
        {
            _balanceDebounce.Stop();
            int value = _balance.Value;
            RunDevice(s => s.SetVolumeBalanceAsync(value));
        };

        _eqDebounce.Tick += (_, _) =>
        {
            _eqDebounce.Stop();
            ApplyCustom(_graph.Values);
        };
        Disposed += (_, _) =>
        {
            _eqDebounce.Dispose();
            _balanceDebounce.Dispose();
        };
    }

    private void UpdateBalanceLabel()
    {
        int v = _balance.Value;
        _balanceValue.Text = v == 0 ? L.T("centered") : v < 0 ? L.F("left +{0}", -v) : L.F("right +{0}", v);
    }

    private void OnPresetPicked()
    {
        var id = SelectedTag<ushort>(_preset);
        if (id == VSeries.CustomPresetId)
        {
            ApplyCustom(Config.Current.LastCustomEq ?? new short[8]);
            return;
        }
        if (VSeries.FindPreset(id) is { } preset) _graph.Values = preset.Values[..8];
        RunDevice(s => s.SetEqualizerAsync(id, null));
    }

    private void OnGraphEdited()
    {
        if (Updating) return;
        Updating = true;
        SelectByTag(_preset, VSeries.CustomPresetId);
        Updating = false;
        _graph.Muted = false;
        _eqDebounce.Stop();
        _eqDebounce.Start();
    }

    private void ApplyCustom(short[] bands)
    {
        var copy = (short[])bands.Clone();
        Config.Update(c => c.LastCustomEq = copy);
        _graph.Values = copy;
        RunDevice(s => s.SetEqualizerAsync(VSeries.CustomPresetId, copy));
    }

    private void LoadProfile()
    {
        if (_profiles.SelectedItem is string name && Config.Current.CustomEqProfiles.TryGetValue(name, out var bands))
            ApplyCustom(bands);
    }

    private void SaveProfile()
    {
        var name = Prompt(L.T("Name of the curve:"), _profiles.SelectedItem as string ?? "");
        if (string.IsNullOrWhiteSpace(name)) return;
        var bands = _graph.Values;
        Config.Update(c => c.CustomEqProfiles[name.Trim()] = bands);
        FillProfiles(name.Trim());
    }

    private void DeleteProfile()
    {
        if (_profiles.SelectedItem is not string name) return;
        Config.Update(c => c.CustomEqProfiles.Remove(name));
        FillProfiles(null);
    }

    private void FillProfiles(string? select)
    {
        _profiles.Items.Clear();
        foreach (var name in Config.Current.CustomEqProfiles.Keys.OrderBy(n => n)) _profiles.Items.Add(name);
        if (select != null) _profiles.SelectedItem = select;
        else if (_profiles.Items.Count > 0) _profiles.SelectedIndex = 0;
    }

    private string? Prompt(string text, string initial)
    {
        using var form = new Form
        {
            Text = "OpenSoundcore", FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ClientSize = new Size(LogicalToDeviceUnits(360), LogicalToDeviceUnits(120)),
            Font = Font, BackColor = Theme.Window, ForeColor = Theme.Text,
        };
        var label = new Label { Text = text, Left = LogicalToDeviceUnits(12), Top = LogicalToDeviceUnits(12), AutoSize = true };
        var box = new TextBox { Text = initial, Left = LogicalToDeviceUnits(12), Top = LogicalToDeviceUnits(38), Width = LogicalToDeviceUnits(336) };
        var ok = new Button { Text = "OK", DialogResult = DialogResult.OK, Left = LogicalToDeviceUnits(186), Top = LogicalToDeviceUnits(78), AutoSize = true };
        var cancel = new Button { Text = L.T("Cancel"), DialogResult = DialogResult.Cancel, Left = LogicalToDeviceUnits(268), Top = LogicalToDeviceUnits(78), AutoSize = true };
        form.Controls.AddRange([label, box, ok, cancel]);
        form.AcceptButton = ok;
        form.CancelButton = cancel;
        return form.ShowDialog(FindForm()) == DialogResult.OK ? box.Text : null;
    }

    public override void RefreshPage()
    {
        var s = State;
        Enabled = s != null && Manager.IsConnected;
        Updating = true;
        try
        {
            bool hasModes = s?.SoundModes != null;
            _modesHeader.Visible = _modes.Visible = hasModes;
            if (hasModes)
                foreach (var rb in _modeButtons) rb.Checked = (byte)rb.Tag! == s!.SoundModes!.Ambient;

            if (_profiles.Items.Count != Config.Current.CustomEqProfiles.Count) FillProfiles(_profiles.SelectedItem as string);

            var eq = s?.Equalizer;
            if (eq != null && !_eqDebounce.Enabled)
            {
                SelectByTag(_preset, eq.PresetId);
                if (eq.PresetId == VSeries.CustomPresetId)
                    _graph.Values = eq.Channel1?[..8] ?? Config.Current.LastCustomEq ?? new short[8];
                else if (VSeries.FindPreset(eq.PresetId) is { } preset)
                    _graph.Values = preset.Values[..8];
                _graph.Muted = eq.PresetId != VSeries.CustomPresetId;
                _graph.Invalidate();
            }

            bool hasBalance = s?.VolumeBalance != null;
            foreach (var c in _balanceRow) c.Visible = hasBalance;
            if (hasBalance && !_balanceDebounce.Enabled) _balance.Value = Math.Clamp(s!.VolumeBalance!.Value, -6, 6);
            UpdateBalanceLabel();
        }
        finally
        {
            Updating = false;
        }
    }
}

// ====================================================================== Gestures

public sealed class GesturesPage : PageBase
{
    private readonly Dictionary<(PressKind, ButtonSide), ComboBox> _combos = new();
    private readonly Label _modeNote;
    private bool _hasLightsBuilt;

    public override string Title => L.T("Gestures");
    public override bool NeedsConnection => true;

    public GesturesPage(AppServices app) : base(app)
    {
        AddHeader(L.T("Touch controls"));
        _modeNote = AddNote("");

        var table = new TableLayoutPanel { ColumnCount = 3, AutoSize = true, BackColor = Theme.Window, Margin = new Padding(0, 4, 0, 4) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        table.Controls.Add(new Label(), 0, 0);
        table.Controls.Add(new Label { Text = L.T("Left earbud"), AutoSize = true, Font = new Font(Font, FontStyle.Bold), ForeColor = Theme.Text }, 1, 0);
        table.Controls.Add(new Label { Text = L.T("Right earbud"), AutoSize = true, Font = new Font(Font, FontStyle.Bold), ForeColor = Theme.Text }, 2, 0);
        int row = 1;
        foreach (var kind in new[] { PressKind.Single, PressKind.Double, PressKind.Triple, PressKind.Long })
        {
            table.Controls.Add(new Label { Text = Names.Press(kind), AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Theme.Text, Margin = new Padding(0, 6, 16, 6) }, 0, row);
            foreach (var side in new[] { ButtonSide.Left, ButtonSide.Right })
            {
                var combo = MakeCombo(220);
                combo.Margin = new Padding(0, 4, 12, 4);
                var k = kind;
                var sd = side;
                combo.SelectionChangeCommitted += (_, _) =>
                {
                    var action = SelectedTag<byte>(combo);
                    RunDevice(s => s.SetButtonActionAsync(k, sd, action));
                };
                _combos[(kind, side)] = combo;
                table.Controls.Add(combo, side == ButtonSide.Left ? 1 : 2, row);
            }
            row++;
        }
        AddFull(table);
        AddButtons(MakeButton(L.T("Reset to defaults"), () =>
        {
            if (MessageBox.Show(FindForm(), L.T("Reset all touch controls to factory defaults?"), "OpenSoundcore",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                RunDevice(s => s.ResetButtonsAsync());
        }));
    }

    private void BuildItems(bool hasLights)
    {
        foreach (var ((kind, _), combo) in _combos)
        {
            combo.Items.Clear();
            foreach (var a in VSeries.ActionsFor(kind, hasLights)) combo.Items.Add(new ComboItem<byte>(Names.Action(a.Key), a.Id));
            combo.Items.Add(new ComboItem<byte>(L.T("Disabled"), VSeries.DisabledAction));
        }
        _hasLightsBuilt = hasLights;
    }

    public override void RefreshPage()
    {
        var s = State;
        Enabled = s?.Buttons != null && Manager.IsConnected;
        if (s == null) return;
        bool hasLights = s.Lights != null;
        if (_combos.Values.First().Items.Count == 0 || hasLights != _hasLightsBuilt) BuildItems(hasLights);
        _modeNote.Text = s.TwsConnected
            ? L.T("Settings below apply while both earbuds are in use.")
            : L.T("Only one earbud is in use: the settings below apply to single-earbud mode.");
        Updating = true;
        foreach (var ((kind, side), combo) in _combos)
        {
            var button = s.GetButton(kind, side);
            if (button == null) continue;
            byte action = button.CurrentAction(s.TwsConnected);
            SelectByTag(combo, action);
            if (combo.SelectedIndex < 0)
            {
                combo.Items.Add(new ComboItem<byte>(L.F("Unknown ({0})", action), action));
                SelectByTag(combo, action);
            }
        }
        Updating = false;
    }
}

// ====================================================================== Multipoint

public sealed class MultipointPage : PageBase
{
    private readonly CheckBox _enabled;
    private readonly ListView _list;

    public override string Title => L.T("Multipoint");
    public override bool NeedsConnection => true;

    public MultipointPage(AppServices app) : base(app)
    {
        AddHeader(L.T("Multipoint connection"));
        AddNote(L.T("The headphones can stay connected to two devices at the same time (for example this PC and a phone)."));
        _enabled = AddCheck(L.T("Allow connection to two devices"), v => RunDevice(s => s.SetDualConnectionsAsync(v)));

        _list = new ListView
        {
            View = View.Details, FullRowSelect = true, MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable,
            Height = LogicalToDeviceUnits(200), Dock = DockStyle.Fill, BackColor = Theme.Surface, ForeColor = Theme.Text,
            Margin = new Padding(0, 8, 0, 4),
        };
        _list.Columns.Add(L.T("Device"), LogicalToDeviceUnits(260));
        _list.Columns.Add(L.T("Address"), LogicalToDeviceUnits(150));
        _list.Columns.Add(L.T("Status"), LogicalToDeviceUnits(140));
        AddFull(_list);
        AddButtons(
            MakeButton(L.T("Connect"), () => WithSelected(d => RunDevice(s => s.DualConnectAsync(d.Mac)))),
            MakeButton(L.T("Disconnect"), () => WithSelected(d => RunDevice(s => s.DualDisconnectAsync(d.Mac)))),
            MakeButton(L.T("Forget"), () => WithSelected(d =>
            {
                if (d.Connected)
                {
                    MessageBox.Show(FindForm(), L.T("Disconnect the device before removing it."), "OpenSoundcore");
                    return;
                }
                RunDevice(s => s.DualForgetAsync(d.Mac));
            })),
            MakeButton(L.T("Refresh"), () => RunDevice(s => s.RefreshAsync())));
    }

    private void WithSelected(Action<DualDevice> action)
    {
        if (_list.SelectedItems.Count == 1 && _list.SelectedItems[0].Tag is DualDevice d) action(d);
    }

    public override void RefreshPage()
    {
        var s = State;
        Enabled = s?.DualConnectionsEnabled != null && Manager.IsConnected;
        Updating = true;
        _enabled.Checked = s?.DualConnectionsEnabled == true;
        Updating = false;
        var selected = _list.SelectedItems.Count == 1 ? (_list.SelectedItems[0].Tag as DualDevice)?.MacString : null;
        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var d in s?.DualDevices ?? new List<DualDevice>())
        {
            var item = new ListViewItem([string.IsNullOrEmpty(d.Name) ? "—" : d.Name, d.MacString, d.Connected ? L.T("connected") : L.T("not connected")])
            {
                Tag = d,
                Font = d.Connected ? new Font(_list.Font, FontStyle.Bold) : _list.Font,
            };
            _list.Items.Add(item);
            if (d.MacString == selected) item.Selected = true;
        }
        _list.EndUpdate();
        _list.Enabled = s?.DualConnectionsEnabled == true;
    }
}

// ====================================================================== Other

public sealed class OtherPage : PageBase
{
    private readonly CheckBox _voicePrompt;
    private readonly CheckBox _gamingMode;
    private readonly CheckBox _autoOff;
    private readonly ComboBox _autoOffDuration;
    private readonly Control[] _lightsControls;
    private readonly CheckBox _lightsEnabled;
    private readonly TrackBar _lightsBrightness;
    private readonly ComboBox _lightsMode;
    private readonly ColorButton _lightsColor;
    private readonly NumericUpDown _lightsAutoOff;

    public override string Title => L.T("Other settings");
    public override bool NeedsConnection => true;

    public OtherPage(AppServices app) : base(app)
    {
        AddHeader(L.T("General"));
        _voicePrompt = AddCheck(L.T("Voice prompts"), v => RunDevice(s => s.SetVoicePromptAsync(v)));
        _gamingMode = AddCheck(L.T("Gaming mode (low latency)"), v => RunManager(() => Manager.SetGamingModeAsync(v)));
        AddNote(L.T("Gaming mode reduces audio latency for games and video at the cost of connection stability."));

        AddHeader(L.T("Auto power off"));
        _autoOff = AddCheck(L.T("Turn off automatically when not in use"), _ => ApplyAutoOff());
        _autoOffDuration = AddRow(L.T("After:"), MakeCombo(160));
        for (int i = 0; i < VSeries.AutoPowerOffMinutes.Length; i++)
            _autoOffDuration.Items.Add(new ComboItem<byte>(L.F("{0} min", VSeries.AutoPowerOffMinutes[i]), (byte)i));
        _autoOffDuration.SelectionChangeCommitted += (_, _) => ApplyAutoOff();

        var lightsHeader = AddHeader(L.T("Lights"));
        _lightsEnabled = AddCheck(L.T("Lights enabled"), _ => ApplyLights());
        _lightsBrightness = AddRow(L.T("Brightness:"), new TrackBar { Minimum = 1, Maximum = 10, Width = S(240) });
        _lightsBrightness.MouseUp += (_, _) => ApplyLights();
        _lightsMode = AddRow(L.T("Mode:"), MakeCombo(200));
        string[] modeNames = [L.T("Always on"), L.T("Breathing"), L.T("Flashing"), L.T("Follow the music")];
        for (byte i = 0; i < modeNames.Length; i++) _lightsMode.Items.Add(new ComboItem<byte>(modeNames[i], i));
        _lightsMode.SelectionChangeCommitted += (_, _) => ApplyLights();
        _lightsColor = AddRow(L.T("Color:"), new ColorButton());
        _lightsColor.ColorChanged += (_, _) => ApplyLights();
        _lightsAutoOff = AddRow(L.T("Turn off after (min):"), new NumericUpDown { Minimum = 1, Maximum = 120, Width = S(80) });
        _lightsAutoOff.ValueChanged += (_, _) => { if (!Updating) ApplyLights(); };
        _lightsControls = [lightsHeader, _lightsEnabled, _lightsBrightness, _lightsMode, _lightsColor, _lightsAutoOff];
    }

    private void ApplyAutoOff()
    {
        if (Updating) return;
        bool enabled = _autoOff.Checked;
        byte index = SelectedTag<byte>(_autoOffDuration);
        RunDevice(s => s.SetAutoPowerOffAsync(enabled, index));
    }

    private void ApplyLights()
    {
        if (Updating || State?.Lights == null) return;
        var target = new LightsState
        {
            Enabled = _lightsEnabled.Checked,
            Brightness = (byte)_lightsBrightness.Value,
            Mode = SelectedTag<byte>(_lightsMode),
            AutoOffMinutes = (byte)_lightsAutoOff.Value,
            Red = _lightsColor.Color.R, Green = _lightsColor.Color.G, Blue = _lightsColor.Color.B,
        };
        RunDevice(s => s.SetLightsAsync(target));
    }

    public override void RefreshPage()
    {
        var s = State;
        Enabled = s != null && Manager.IsConnected;
        if (s == null) return;
        Updating = true;
        _voicePrompt.Visible = s.VoicePrompt != null;
        _voicePrompt.Checked = s.VoicePrompt == true;
        _gamingMode.Visible = s.GamingMode != null;
        _gamingMode.Checked = s.GamingMode == true;
        _autoOff.Enabled = _autoOffDuration.Enabled = s.AutoPowerOff != null;
        if (s.AutoPowerOff != null)
        {
            _autoOff.Checked = s.AutoPowerOff.Enabled;
            SelectByTag(_autoOffDuration, s.AutoPowerOff.Index);
        }
        bool lights = s.Lights != null;
        foreach (var c in _lightsControls)
        {
            c.Visible = lights;
            if (Grid.GetControlFromPosition(0, Grid.GetRow(c)) is Label label && label != c) label.Visible = lights;
        }
        if (lights)
        {
            var l = s.Lights!;
            _lightsEnabled.Checked = l.Enabled;
            _lightsBrightness.Value = Math.Clamp((int)l.Brightness, 1, 10);
            SelectByTag(_lightsMode, l.Mode);
            _lightsColor.Color = Color.FromArgb(l.Red, l.Green, l.Blue);
            _lightsAutoOff.Value = Math.Clamp((int)l.AutoOffMinutes, 1, 120);
        }
        Updating = false;
    }
}

// ====================================================================== On connect defaults

public sealed class DefaultsPage : PageBase
{
    private readonly ComboBox _soundMode;
    private readonly Label _soundModeNote;
    private readonly ComboBox _eq;
    private readonly ComboBox _gaming;

    public override string Title => L.T("On connect");

    public DefaultsPage(AppServices app) : base(app)
    {
        AddHeader(L.T("Apply when the headphones connect"));
        AddNote(L.T("These settings are applied automatically every time the headphones connect to this PC, so they always start in the mode you prefer."));

        _soundMode = AddRow(L.T("Noise canceling mode:"), MakeCombo(260));
        _soundMode.Items.Add(new ComboItem<string>(L.T("Don't change"), "none"));
        _soundMode.Items.Add(new ComboItem<string>(L.T("Noise canceling"), "NoiseCanceling"));
        _soundMode.Items.Add(new ComboItem<string>(L.T("Transparency"), "Transparency"));
        _soundMode.Items.Add(new ComboItem<string>(L.T("Normal mode"), "Normal"));
        _soundMode.SelectionChangeCommitted += (_, _) => Config.Update(c => c.DefaultSoundMode = SelectedTag<string>(_soundMode) ?? "none");
        _soundModeNote = AddNote("");

        _eq = AddRow(L.T("Equalizer:"), MakeCombo(260));
        _eq.Items.Add(new ComboItem<int>(L.T("Don't change"), -1));
        foreach (var p in VSeries.Presets) _eq.Items.Add(new ComboItem<int>(p.Name, p.Id));
        _eq.Items.Add(new ComboItem<int>(L.T("Custom (last curve)"), VSeries.CustomPresetId));
        _eq.SelectionChangeCommitted += (_, _) => Config.Update(c => c.DefaultEqPreset = SelectedTag<int>(_eq));

        _gaming = AddRow(L.T("Gaming mode:"), MakeCombo(260));
        _gaming.Items.Add(new ComboItem<string>(L.T("Don't change"), "none"));
        _gaming.Items.Add(new ComboItem<string>(L.T("On"), "on"));
        _gaming.Items.Add(new ComboItem<string>(L.T("Off"), "off"));
        _gaming.SelectionChangeCommitted += (_, _) => Config.Update(c => c.DefaultGamingMode = SelectedTag<string>(_gaming) ?? "none");

        AddButtons(MakeButton(L.T("Apply now"), async () =>
        {
            try { await Manager.ReconnectAsync(); }
            catch (Exception e) { (FindForm() as MainForm)?.ShowError(e.Message); }
        }));
    }

    public override void RefreshPage()
    {
        Updating = true;
        var c = Config.Current;
        SelectByTag(_soundMode, c.DefaultSoundMode);
        if (_soundMode.SelectedIndex < 0) _soundMode.SelectedIndex = 0;
        SelectByTag(_eq, c.DefaultEqPreset);
        if (_eq.SelectedIndex < 0) _eq.SelectedIndex = 0;
        SelectByTag(_gaming, c.DefaultGamingMode);
        if (_gaming.SelectedIndex < 0) _gaming.SelectedIndex = 0;
        Updating = false;

        var support = Manager.CurrentDeviceSupportsSoundModes;
        _soundMode.Enabled = support != false;
        _soundModeNote.Text = support switch
        {
            false => L.F("{0} has no noise canceling modes (open-ear design), so this option is not available for it. It will work automatically with Soundcore models that support ANC.",
                string.IsNullOrEmpty(Manager.DeviceName) ? L.T("This model") : Manager.DeviceName),
            null => L.T("Connect the headphones once to detect whether they support noise canceling modes."),
            _ => L.T("The selected mode is switched on right after the headphones connect."),
        };
    }
}
