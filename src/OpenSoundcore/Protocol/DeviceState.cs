namespace OpenSoundcore.Protocol;

public enum ButtonSide : byte { Left = 0, Right = 1 }

public enum PressKind { Single, Double, Triple, Long }

public enum BatteryScale
{
    /// <summary>Raw 0..9, shown as (raw+1)*10 % (V20i / V40i).</summary>
    ZeroToNine,
    /// <summary>Raw 0..5, shown as raw*20 %.</summary>
    ZeroToFive,
    /// <summary>Raw 0..10, shown as raw*10 %.</summary>
    ZeroToTen,
    /// <summary>Raw value is already a percentage.</summary>
    Percent,
}

public sealed class BatteryInfo
{
    public int Raw { get; set; }
    public int Percent { get; set; }
    public bool? Charging { get; set; }

    public BatteryInfo Clone() => (BatteryInfo)MemberwiseClone();

    public static BatteryInfo? FromRaw(byte raw, BatteryScale scale, bool? charging = null)
    {
        if (raw == 0xFF) return null;
        int percent = scale switch
        {
            BatteryScale.ZeroToNine => (raw + 1) * 10,
            BatteryScale.ZeroToFive => raw * 20,
            BatteryScale.ZeroToTen => raw * 10,
            _ => raw,
        };
        return new BatteryInfo { Raw = raw, Percent = Math.Clamp(percent, 0, 100), Charging = charging };
    }
}

public sealed class EqualizerState
{
    public ushort PresetId { get; set; }
    /// <summary>Band adjustments in tenths of dB (10 bands, last two are "invisible").</summary>
    public short[]? Channel1 { get; set; }
    public short[]? Channel2 { get; set; }

    public EqualizerState Clone() => new()
    {
        PresetId = PresetId,
        Channel1 = (short[]?)Channel1?.Clone(),
        Channel2 = (short[]?)Channel2?.Clone(),
    };
}

public sealed class ButtonState
{
    public PressKind Kind { get; init; }
    public ButtonSide Side { get; init; }
    /// <summary>Low nibble: action while both earbuds are connected, high nibble: single earbud.</summary>
    public byte Raw { get; set; }

    public byte CurrentAction(bool twsConnected) => (byte)(twsConnected ? Raw & 0x0F : Raw >> 4);

    public byte WithCurrentAction(bool twsConnected, byte action)
    {
        action &= 0x0F;
        return twsConnected
            ? (byte)((Raw & 0xF0) | action)
            : (byte)((Raw & 0x0F) | (action << 4));
    }

    public ButtonState Clone() => (ButtonState)MemberwiseClone();
}

public sealed class LightsState
{
    public bool Enabled { get; set; }
    public byte Brightness { get; set; }
    public byte AutoOffMinutes { get; set; }
    public byte Mode { get; set; }
    public byte Red { get; set; }
    public byte Green { get; set; }
    public byte Blue { get; set; }

    public LightsState Clone() => (LightsState)MemberwiseClone();
}

public sealed class AutoPowerOffState
{
    public bool Enabled { get; set; }
    public byte Index { get; set; }

    public AutoPowerOffState Clone() => (AutoPowerOffState)MemberwiseClone();
}

/// <summary>Noise canceling / transparency / normal (only on models that support it).</summary>
public sealed class SoundModesState
{
    public const byte NoiseCanceling = 0, Transparency = 1, Normal = 2;

    public byte Ambient { get; set; }
    public byte NoiseCancelingMode { get; set; }
    public byte TransparencyMode { get; set; }
    public byte CustomNoiseCanceling { get; set; }

    public byte[] ToBytes() => [Ambient, NoiseCancelingMode, TransparencyMode, CustomNoiseCanceling];

    public SoundModesState Clone() => (SoundModesState)MemberwiseClone();

    /// <summary>Strict parser for the common 4-byte layout. Devices without ANC (e.g. V40i) answer with a different stub.</summary>
    public static SoundModesState? TryParse(byte[] body)
    {
        if (body.Length != 4 || body[0] > 2 || body[1] > 3 || body[2] > 1) return null;
        return new SoundModesState
        {
            Ambient = body[0], NoiseCancelingMode = body[1], TransparencyMode = body[2], CustomNoiseCanceling = body[3],
        };
    }
}

public sealed class DualDevice
{
    public bool Connected { get; set; }
    public byte[] Mac { get; init; } = new byte[6];
    public string Name { get; init; } = "";

    public string MacString => string.Join(":", Mac.Select(b => b.ToString("X2")));

    public DualDevice Clone() => new() { Connected = Connected, Mac = (byte[])Mac.Clone(), Name = Name };
}

/// <summary>Snapshot of everything we know about the connected headphones.</summary>
public sealed class DeviceState
{
    public string ProfileName { get; set; } = "";
    public string? ModelId { get; set; }
    public bool TwsConnected { get; set; } = true;
    public int HostDevice { get; set; }

    public BatteryInfo? Left { get; set; }
    public BatteryInfo? Right { get; set; }
    public BatteryInfo? Case { get; set; }

    public string? FirmwareLeft { get; set; }
    public string? FirmwareRight { get; set; }
    public string? Serial { get; set; }

    public EqualizerState? Equalizer { get; set; }
    public ButtonState[]? Buttons { get; set; }
    public LightsState? Lights { get; set; }
    public bool? VoicePrompt { get; set; }
    public AutoPowerOffState? AutoPowerOff { get; set; }
    public bool? GamingMode { get; set; }
    public int? VolumeBalance { get; set; }
    public bool? DualConnectionsEnabled { get; set; }
    public List<DualDevice> DualDevices { get; set; } = new();
    public SoundModesState? SoundModes { get; set; }

    public byte[]? RawState { get; set; }
    public List<string> ParseNotes { get; set; } = new();

    public int? MinBatteryPercent
    {
        get
        {
            var values = new[] { Left, Right }.Where(b => b != null).Select(b => b!.Percent).ToList();
            return values.Count == 0 ? null : values.Min();
        }
    }

    public bool AnyCharging => Left?.Charging == true || Right?.Charging == true;

    public ButtonState? GetButton(PressKind kind, ButtonSide side) =>
        Buttons?.FirstOrDefault(b => b.Kind == kind && b.Side == side);

    public DeviceState Clone() => new()
    {
        ProfileName = ProfileName,
        ModelId = ModelId,
        TwsConnected = TwsConnected,
        HostDevice = HostDevice,
        Left = Left?.Clone(),
        Right = Right?.Clone(),
        Case = Case?.Clone(),
        FirmwareLeft = FirmwareLeft,
        FirmwareRight = FirmwareRight,
        Serial = Serial,
        Equalizer = Equalizer?.Clone(),
        Buttons = Buttons?.Select(b => b.Clone()).ToArray(),
        Lights = Lights?.Clone(),
        VoicePrompt = VoicePrompt,
        AutoPowerOff = AutoPowerOff?.Clone(),
        GamingMode = GamingMode,
        VolumeBalance = VolumeBalance,
        DualConnectionsEnabled = DualConnectionsEnabled,
        DualDevices = DualDevices.Select(d => d.Clone()).ToList(),
        SoundModes = SoundModes?.Clone(),
        RawState = (byte[]?)RawState?.Clone(),
        ParseNotes = new List<string>(ParseNotes),
    };
}
