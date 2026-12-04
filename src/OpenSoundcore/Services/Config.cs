using System.Text.Json;
using System.Text.Json.Serialization;
using OpenSoundcore.Protocol;

namespace OpenSoundcore.Services;

public sealed class AppConfig
{
    // device
    public string? DeviceAddress { get; set; }
    public string? DeviceName { get; set; }
    public bool AutoConnect { get; set; } = true;
    public string Profile { get; set; } = "auto"; // auto | vseries | generic
    public BatteryScale BatteryScale { get; set; } = BatteryScale.ZeroToNine;

    // applied every time the headphones connect
    public string DefaultSoundMode { get; set; } = "none"; // none | NoiseCanceling | Transparency | Normal
    public int DefaultEqPreset { get; set; } = -1;          // -1 = keep, preset id, 0xFEFE = custom curve
    public string DefaultGamingMode { get; set; } = "none"; // none | on | off
    /// <summary>Remembered per device address: does the model support noise canceling modes?</summary>
    public Dictionary<string, bool> SoundModeSupport { get; set; } = new();

    // interface
    public string Language { get; set; } = "auto"; // auto | ru | en
    public string Theme { get; set; } = "system"; // system | light | dark
    public bool MinimizeToTray { get; set; } = true;
    public string TrayIconColor { get; set; } = "auto"; // auto | light | dark
    public string TrayLeftClick { get; set; } = "settings"; // settings | menu | next_eq | toggle_gaming_mode | none
    public bool TrayShowEqualizer { get; set; } = true;
    public bool TrayShowDualConnect { get; set; } = true;
    public bool TrayShowBatteryBar { get; set; } = true;
    public bool NotifyOnConnect { get; set; } = true;
    public bool NotifyLowBattery { get; set; } = true;
    public int LowBatteryThreshold { get; set; } = 20;

    // separate numeric tray battery icons
    public bool TrayBatteryIcons { get; set; }
    public bool TrayBatteryLeft { get; set; } = true;
    public bool TrayBatteryRight { get; set; } = true;
    public bool TrayBatteryCase { get; set; } = true;
    public string TrayBatteryTextColor { get; set; } = "#FFFFFF";
    public string TrayBatteryBackColor { get; set; } = "#2D7FF9";
    public bool TrayBatteryTransparent { get; set; }
    public bool TrayBatteryBold { get; set; } = true;
    public int TrayBatteryTextSize { get; set; } = 100;

    // hotkeys
    public bool HotkeysEnabled { get; set; }
    public Dictionary<string, string> Hotkeys { get; set; } = new();

    // remote control
    public bool HttpEnabled { get; set; }
    public int HttpPort { get; set; } = 21201;
    public bool HttpAllowLan { get; set; }
    public string? HttpSecret { get; set; }

    // saved custom EQ curves (name -> 8 bands in tenths of dB)
    public Dictionary<string, short[]> CustomEqProfiles { get; set; } = new();
    public short[]? LastCustomEq { get; set; }

    public bool FirstRunDone { get; set; }
}

public static class Config
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppConfig Current { get; private set; } = new();

    public static event Action? Changed;

    public static void Load()
    {
        try
        {
            if (File.Exists(AppPaths.ConfigFile))
                Current = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(AppPaths.ConfigFile), Options) ?? new AppConfig();
        }
        catch (Exception e)
        {
            Log.Error("Failed to read config, using defaults", e);
            Current = new AppConfig();
        }
    }

    public static void Save()
    {
        try
        {
            var tmp = AppPaths.ConfigFile + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Current, Options));
            File.Move(tmp, AppPaths.ConfigFile, overwrite: true);
        }
        catch (Exception e)
        {
            Log.Error("Failed to save config", e);
        }
        Changed?.Invoke();
    }

    public static void Update(Action<AppConfig> change)
    {
        change(Current);
        Save();
    }
}
