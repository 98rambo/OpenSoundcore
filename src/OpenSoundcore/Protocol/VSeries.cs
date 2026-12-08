// Protocol profile for the Soundcore "V" open-ear series (V20i = A3876, V40i = A3878).
// Layout, presets, button ids and the DRC algorithm are ported from OpenSCQ30's A3876 module
// (https://github.com/Oppzippy/OpenSCQ30, GPL-3.0-or-later). The A3878 layout was verified
// against a real state packet captured from a soundcore V40i (firmware 00.30).

using System.Text;

namespace OpenSoundcore.Protocol;

public sealed record EqPreset(ushort Id, string Name, short[] Values);

public sealed record ButtonAction(byte Id, string Key);

public static class Commands
{
    public static readonly Command RequestState = new(0x01, 0x01);
    public static readonly Command TwsStatus = new(0x01, 0x02);
    public static readonly Command BatteryLevel = new(0x01, 0x03);
    public static readonly Command BatteryCharging = new(0x01, 0x04);
    public static readonly Command SerialAndFirmware = new(0x01, 0x05);
    public static readonly Command VoicePromptUpdate = new(0x01, 0x10);
    public static readonly Command GamingModeUpdate = new(0x01, 0x11);

    public static readonly Command SetAutoPowerOff = new(0x01, 0x86);
    public static readonly Command SetGamingMode = new(0x01, 0x87);
    public static readonly Command SetVoicePrompt = new(0x01, 0x90);

    public static readonly Command SetEqualizerWithDrc = new(0x02, 0x83);

    public static readonly Command SoundModes = new(0x06, 0x01);
    public static readonly Command SetSoundModes = new(0x06, 0x81);

    public static readonly Command SetButtonAction = new(0x04, 0x81);
    public static readonly Command ResetButtons = new(0x04, 0x82);

    public static readonly Command DualDevices = new(0x0B, 0x01);
    public static readonly Command DualDisconnect = new(0x0B, 0x81);
    public static readonly Command DualConnect = new(0x0B, 0x82);
    public static readonly Command DualForget = new(0x0B, 0x83);
    public static readonly Command SetDualConnections = new(0x0B, 0x84);

    public static readonly Command SetLightsBrightness = new(0x0E, 0x82);
    public static readonly Command SetLightsAutoOff = new(0x0E, 0x84);
    public static readonly Command SetLightsColor = new(0x0E, 0x85);
    public static readonly Command SetLightsMode = new(0x0E, 0x86);
    public static readonly Command SetLightsEnabled = new(0x0E, 0x87);

    public static readonly Command SetVolumeBalance = new(0x10, 0x8C);
}

public static class VSeries
{
    public const ushort CustomPresetId = 0xFEFE;
    public const short MinVolume = -120;
    public const short MaxVolume = 134;
    /// <summary>UI limits for custom EQ bands, tenths of dB (same as the official app / OpenSCQ30).</summary>
    public const short UiMinVolume = -60;
    public const short UiMaxVolume = 60;
    public const byte DisabledAction = 0x0F;

    public static readonly int[] BandHz = [100, 200, 400, 800, 1600, 3200, 6400, 12800];
    public static readonly int[] AutoPowerOffMinutes = [10, 20, 30, 60];

    /// <summary>
    /// Models that acknowledge a gaming-mode change on a long-lived control connection but only start using
    /// it when the command arrives on a freshly opened one. Seen on the V40i (A3878) in a short click test, which
    /// the slow buffer change of gaming mode may have skewed; kept as a precaution since it only costs a second.
    /// </summary>
    public static bool GamingModeNeedsFreshConnection(string? modelId) => modelId == "A3878";
    public static readonly string[] LightModes = ["LightOn", "Breathing", "Flash", "MusicFollows"];

    public static readonly (PressKind Kind, ButtonSide Side)[] ButtonOrder =
    [
        (PressKind.Single, ButtonSide.Left), (PressKind.Single, ButtonSide.Right),
        (PressKind.Double, ButtonSide.Left), (PressKind.Double, ButtonSide.Right),
        (PressKind.Triple, ButtonSide.Left), (PressKind.Triple, ButtonSide.Right),
        (PressKind.Long, ButtonSide.Left), (PressKind.Long, ButtonSide.Right),
    ];

    public static byte ButtonId(PressKind kind) => kind switch
    {
        PressKind.Single => 2,
        PressKind.Double => 0,
        PressKind.Triple => 5,
        PressKind.Long => 1,
        _ => 0,
    };

    private static readonly ButtonAction[] MinimalActions =
    [
        new(0, "VolumeUp"), new(1, "VolumeDown"), new(2, "PreviousSong"), new(3, "NextSong"), new(6, "PlayPause"),
    ];

    private static readonly ButtonAction[] FullActions =
    [
        new(0, "VolumeUp"), new(1, "VolumeDown"), new(2, "PreviousSong"), new(3, "NextSong"),
        new(5, "VoiceAssistant"), new(6, "PlayPause"),
    ];

    private static readonly ButtonAction LightsAction = new(14, "Lights");

    public static IReadOnlyList<ButtonAction> ActionsFor(PressKind kind, bool hasLights)
    {
        if (kind == PressKind.Single) return MinimalActions;
        return hasLights ? [.. FullActions, LightsAction] : FullActions;
    }

    public static readonly EqPreset[] Presets =
    [
        new(0, "Soundcore Signature", [0, 0, 0, 0, 0, 0, 0, 0, 0, -120]),
        new(1, "Balanced", [53, -21, -9, -16, 12, -39, -32, 2, 0, -120]),
        new(2, "Bass Booster", [40, 30, 10, 0, 0, 0, 0, 0, 0, -120]),
        new(4, "Classical", [30, 30, -20, -20, 0, 20, 30, 40, 0, -120]),
        new(5, "Spoken Word", [-30, 20, 40, 40, 30, 20, 0, -20, 0, -120]),
        new(6, "Dance", [20, -30, -10, 10, 20, 20, 10, -30, 0, -120]),
        new(7, "Deep", [20, 10, 30, 30, 20, -20, -40, -50, 0, -120]),
        new(8, "Electronic", [30, 20, -20, 20, 10, 20, 30, 30, 0, -120]),
        new(9, "Flat", [-20, -20, -10, 0, 0, 0, -20, -20, 0, -120]),
        new(10, "Hip-Hop", [20, 30, -10, -10, 20, -10, 20, 30, 0, -120]),
        new(11, "Jazz", [20, 20, -20, -20, 0, 20, 30, 40, 0, -120]),
        new(12, "Latin", [0, 0, -20, -20, -20, 0, 30, 50, 0, -120]),
        new(13, "Lounge", [-10, 20, 40, 30, 0, -20, 20, 10, 0, -120]),
        new(14, "Piano", [0, 30, 30, 20, 40, 50, 30, 40, 0, -120]),
        new(15, "Pop", [-10, 10, 30, 30, 10, -10, -20, -30, 0, -120]),
        new(16, "R&B", [60, 20, -20, -20, 20, 30, 30, 40, 0, -120]),
        new(17, "Rock", [30, 20, -10, -10, 10, 30, 40, 50, 0, -120]),
        new(18, "Small Speakers", [40, 30, 10, 0, -20, -30, -40, -40, 0, -120]),
        new(19, "Podcast", [-30, -20, 10, 20, 20, 10, 0, -30, 0, -120]),
        new(20, "Treble Booster", [0, 0, -20, 0, -10, -50, 50, 10, 0, -120]),
        new(21, "Treble Reducer", [0, 0, 0, -20, -30, -40, -40, -60, 0, -120]),
        new(30, "Volume Booster", [20, 30, 40, 50, 60, 60, 50, 40, 0, -120]),
    ];

    public static EqPreset? FindPreset(ushort id) => Presets.FirstOrDefault(p => p.Id == id);

    // ------------------------------------------------------------------ state parsing

    public static DeviceState ParseState(byte[] body, BatteryScale scale, bool commonOnly)
    {
        var state = new DeviceState { RawState = body, ProfileName = commonOnly ? "Generic" : "V-series (A3876/A3878)" };
        var r = new ByteReader(body);

        // ---- Common prefix shared by most Soundcore TWS devices
        if (body.Length < 2) { state.ParseNotes.Add("State packet is too short"); return state; }
        byte host = r.Next(), tws = r.Next();
        if (host <= 1 && tws <= 1) { state.HostDevice = host; state.TwsConnected = tws == 1; }
        else state.ParseNotes.Add($"Unexpected TWS status bytes {host:X2} {tws:X2}");

        // Battery is either 2 bytes (levels) or 4 bytes (levels + charging). Detect via firmware anchor.
        int batteryLength = IsFirmwareSlot(body, 4) ? 2 : IsFirmwareSlot(body, 6) ? 4 : -1;
        if (batteryLength < 0)
        {
            state.ParseNotes.Add("Could not locate firmware version; only raw data is available");
            return state;
        }
        byte bl = r.Next(), br = r.Next();
        bool? cl = null, cr = null;
        if (batteryLength == 4) { cl = r.Next() == 1; cr = r.Next() == 1; }
        state.Left = BatteryInfo.FromRaw(bl, scale, cl);
        state.Right = BatteryInfo.FromRaw(br, scale, cr);

        state.FirmwareLeft = ReadFirmware(r.Take(5));
        state.FirmwareRight = ReadFirmware(r.Take(5));

        if (!r.Has(16)) { state.ParseNotes.Add("No serial number"); return state; }
        var serial = Encoding.ASCII.GetString(r.Take(16));
        if (serial.All(char.IsAsciiLetterOrDigit))
        {
            state.Serial = serial;
            if (serial.Length >= 4 && serial[..4].All(char.IsAsciiDigit)) state.ModelId = "A" + serial[..4];
        }
        else state.ParseNotes.Add("Serial number is not alphanumeric");

        if (commonOnly || batteryLength != 2)
        {
            if (!commonOnly) state.ParseNotes.Add("Unknown layout after the serial number (4-byte battery block)");
            return state;
        }

        // ---- V-series tail: 52 bytes after the serial number
        if (!r.Has(52))
        {
            state.ParseNotes.Add($"V-series tail expects 52 bytes, got {r.Remaining}");
            return state;
        }

        var unknown1 = r.Take(6);
        if (unknown1[5] != 0xFF && unknown1[5] <= 10) state.Case = BatteryInfo.FromRaw(unknown1[5], scale);

        ushort presetId = (ushort)(r.Next() | (r.Next() << 8));
        var ch1 = ReadVolumes(r.Take(10));
        var ch2 = ReadVolumes(r.Take(10));
        state.Equalizer = new EqualizerState { PresetId = presetId, Channel1 = ch1, Channel2 = ch2 };
        if (presetId != CustomPresetId && FindPreset(presetId) == null)
            state.ParseNotes.Add($"Unknown EQ preset id 0x{presetId:X4}");

        r.Skip(1);

        var buttons = new ButtonState[8];
        for (int i = 0; i < 8; i++)
            buttons[i] = new ButtonState { Kind = ButtonOrder[i].Kind, Side = ButtonOrder[i].Side, Raw = r.Next() };
        state.Buttons = buttons;

        var lights = r.Take(7);
        if (lights[0] <= 1 && lights[1] is >= 1 and <= 10 && lights[3] <= 3)
        {
            state.Lights = new LightsState
            {
                Enabled = lights[0] == 1, Brightness = lights[1], AutoOffMinutes = lights[2], Mode = lights[3],
                Red = lights[4], Green = lights[5], Blue = lights[6],
            };
        }

        r.Skip(1);
        state.VoicePrompt = ReadBool(r.Next(), "voice prompt", state);
        byte apoEnabled = r.Next(), apoIndex = r.Next();
        if (apoEnabled <= 1 && apoIndex < AutoPowerOffMinutes.Length)
            state.AutoPowerOff = new AutoPowerOffState { Enabled = apoEnabled == 1, Index = apoIndex };
        else state.ParseNotes.Add($"Unexpected auto power off bytes {apoEnabled:X2} {apoIndex:X2}");
        r.Skip(1);
        state.GamingMode = ReadBool(r.Next(), "gaming mode", state);
        byte balance = r.Next();
        if (balance is >= 94 and <= 106) state.VolumeBalance = balance - 100;
        else state.ParseNotes.Add($"Unexpected volume balance byte {balance:X2}");
        state.DualConnectionsEnabled = ReadBool(r.Next(), "dual connections", state);
        return state;
    }

    private static bool? ReadBool(byte b, string name, DeviceState state)
    {
        if (b <= 1) return b == 1;
        state.ParseNotes.Add($"Unexpected {name} byte {b:X2}");
        return null;
    }

    private static bool IsFirmwareSlot(byte[] body, int offset)
    {
        if (body.Length < offset + 10) return false;
        bool left = IsFirmware(body.AsSpan(offset, 5)) || IsEmptyFirmware(body.AsSpan(offset, 5));
        bool right = IsFirmware(body.AsSpan(offset + 5, 5)) || IsEmptyFirmware(body.AsSpan(offset + 5, 5));
        return left && right && (IsFirmware(body.AsSpan(offset, 5)) || IsFirmware(body.AsSpan(offset + 5, 5)));
    }

    private static bool IsFirmware(ReadOnlySpan<byte> s) =>
        s.Length == 5 && char.IsAsciiDigit((char)s[0]) && char.IsAsciiDigit((char)s[1]) && s[2] == (byte)'.'
        && char.IsAsciiDigit((char)s[3]) && char.IsAsciiDigit((char)s[4]);

    private static bool IsEmptyFirmware(ReadOnlySpan<byte> s)
    {
        foreach (var b in s) if (b != 0x00 && b != 0xFF) return false;
        return true;
    }

    public static string? ReadFirmware(ReadOnlySpan<byte> s) => IsFirmware(s) ? Encoding.ASCII.GetString(s) : null;

    private static short[]? ReadVolumes(ReadOnlySpan<byte> bytes)
    {
        if (bytes[0] == 0xFF) return null;
        var result = new short[bytes.Length];
        for (int i = 0; i < bytes.Length; i++) result[i] = (short)(bytes[i] + MinVolume);
        return result;
    }

    public static List<DualDevice> ParseDualDevices(byte[] body, out int total, out int index)
    {
        total = body.Length > 0 ? body[0] : 0;
        index = body.Length > 1 ? body[1] : 0;
        var list = new List<DualDevice>();
        int pos = 2;
        while (pos + 8 <= body.Length)
        {
            int length = body[pos];
            if (length < 8) break;
            bool connected = body[pos + 1] == 1;
            var mac = body.AsSpan(pos + 2, 6).ToArray();
            int nameLength = Math.Min(length - 8, body.Length - pos - 8);
            var nameBytes = body.AsSpan(pos + 8, Math.Max(0, nameLength));
            int zero = nameBytes.IndexOf((byte)0);
            if (zero >= 0) nameBytes = nameBytes[..zero];
            // Names are truncated to 32 bytes by the device, which can cut a UTF-8 sequence in half.
            var name = Encoding.UTF8.GetString(nameBytes).TrimEnd('�').Trim();
            list.Add(new DualDevice { Connected = connected, Mac = mac, Name = name });
            pos += length;
        }
        return list;
    }

    // ------------------------------------------------------------------ packet builders

    public static byte VolumeToByte(short value) => (byte)(Math.Clamp(value, MinVolume, MaxVolume) - MinVolume);

    /// <summary>Builds the 10-band values sent to the device for a preset or a custom 8-band curve.</summary>
    public static short[] FullBands(ushort presetId, IReadOnlyList<short>? custom)
    {
        if (presetId != CustomPresetId && FindPreset(presetId) is { } preset) return (short[])preset.Values.Clone();
        var bands = new short[10];
        if (custom != null)
            for (int i = 0; i < Math.Min(8, custom.Count); i++) bands[i] = custom[i];
        // invisible bands are fixed to 0 for custom curves
        return bands;
    }

    public static byte[] EqualizerBody(ushort presetId, short[] bands10)
    {
        var drc = ApplyDrc(bands10);
        var body = new byte[2 + 10 + 10];
        body[0] = (byte)(presetId & 0xFF);
        body[1] = (byte)(presetId >> 8);
        for (int i = 0; i < 10; i++)
        {
            body[2 + i] = VolumeToByte(bands10[i]);
            body[12 + i] = VolumeToByte(drc[i]);
        }
        return body;
    }

    /// <summary>Dynamic range compression curve the firmware expects next to the EQ values.</summary>
    public static short[] ApplyDrc(short[] adjustments)
    {
        var a = adjustments.Select(v => v / 10.0).ToArray();
        const double S = 0.85, L = 0.95;
        double lowsSubtraction = a[2] * 0.81 * S;
        double highsSubtraction = a[5] * 0.81 * S;

        double[,] c =
        {
            { 1.26, -0.71 * S, 0.177, -0.0494, 0.0345, -0.0197, 0.0075, -0.00217 },
            { -0.71 * S, 1.73 * L, 0.0, 0.204, -0.068, 0.045, -0.0235, 0.0075 },
            { 0.177, -0.81 * S, 1.73 * L, -0.81 * S, 0.208, -0.07, 0.045, -0.0197 },
            { -0.0494, 0.204, 0.0, 1.73 * L, -0.82 * S, 0.208, -0.068, 0.0345 },
            { 0.0345, -0.068, 0.208, -0.82 * S, 1.73 * L, 0.0, 0.204, -0.0494 },
            { -0.0197, 0.045, -0.07, 0.208, -0.81 * S, 1.73 * L, -0.81 * S, 0.177 },
            { 0.0075, -0.0235, 0.045, -0.068, 0.204, 0.0, 1.83 * L, -0.71 * S },
            { -0.00217, 0.0075, -0.0197, 0.0345, -0.0494, 0.177, -0.71 * S, 1.5 },
        };

        short[] defaults = [0, 0, 0, 0, 0, 0, 0, 0, 0, -120];
        var result = new short[adjustments.Length];
        for (int band = 0; band < result.Length; band++)
        {
            if (band >= 8)
            {
                result[band] = band < defaults.Length ? defaults[band] : (short)0;
                continue;
            }
            double acc = 0;
            for (int j = 0; j < 8 && j < a.Length; j++)
            {
                if ((band == 1 || band == 3) && j == 2) acc -= lowsSubtraction;
                else if ((band == 4 || band == 6) && j == 5) acc -= highsSubtraction;
                else acc += a[j] * c[band, j];
            }
            double value = acc / 10.0 * 10.0;
            result[band] = (short)Math.Clamp(Math.Round(value, MidpointRounding.AwayFromZero), MinVolume, MaxVolume);
        }
        return result;
    }

    private sealed class ByteReader(byte[] data)
    {
        private int _pos;
        public int Remaining => data.Length - _pos;
        public bool Has(int n) => _pos + n <= data.Length;
        public byte Next() => _pos < data.Length ? data[_pos++] : (byte)0xFF;

        public ReadOnlySpan<byte> Take(int n)
        {
            if (!Has(n))
            {
                var padded = new byte[n];
                Array.Fill(padded, (byte)0xFF);
                data.AsSpan(_pos, Math.Max(0, Remaining)).CopyTo(padded);
                _pos = data.Length;
                return padded;
            }
            var span = data.AsSpan(_pos, n);
            _pos += n;
            return span;
        }

        public void Skip(int n) => _pos = Math.Min(data.Length, _pos + n);
    }
}
