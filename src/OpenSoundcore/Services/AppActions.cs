using OpenSoundcore.Protocol;

namespace OpenSoundcore.Services;

public sealed record AppAction(string Id, string Title, Func<Task> Run, Func<bool> IsAvailable);

/// <summary>Named actions shared by global hotkeys, tray left-click and the HTTP remote control.</summary>
public sealed class AppActions
{
    private readonly DeviceManager _manager;
    private readonly Action _showSettings;

    public IReadOnlyList<AppAction> All { get; }

    public AppActions(DeviceManager manager, Action showSettings)
    {
        _manager = manager;
        _showSettings = showSettings;
        All =
        [
            new("toggle_connect", L.T("Connect / disconnect headphones"), () => _manager.ToggleConnectionAsync(), () => _manager.DeviceAddress != null),
            new("connect", L.T("Connect headphones"), () => _manager.ConnectAsync(userInitiated: true), () => _manager.DeviceAddress != null),
            new("disconnect", L.T("Disconnect headphones"), () => _manager.DisconnectAsync(disconnectAudio: true), () => _manager.DeviceAddress != null),
            new("next_mode", L.T("Next noise canceling mode"), CycleModeAsync, HasModes),
            new("mode_noise_canceling", L.T("Mode: noise canceling"), () => SetModeAsync(SoundModesState.NoiseCanceling), HasModes),
            new("mode_transparency", L.T("Mode: transparency"), () => SetModeAsync(SoundModesState.Transparency), HasModes),
            new("mode_normal", L.T("Mode: normal"), () => SetModeAsync(SoundModesState.Normal), HasModes),
            new("next_eq", L.T("Next equalizer preset"), () => CycleEqualizerAsync(+1), HasEqualizer),
            new("prev_eq", L.T("Previous equalizer preset"), () => CycleEqualizerAsync(-1), HasEqualizer),
            new("eq_signature", L.T("Equalizer: Soundcore Signature"), () => SetPresetAsync(0), HasEqualizer),
            new("eq_custom", L.T("Equalizer: custom curve"), SetCustomAsync, HasEqualizer),
            new("toggle_gaming_mode", L.T("Toggle gaming mode"), ToggleGamingModeAsync, () => _manager.State?.GamingMode != null),
            new("toggle_voice_prompt", L.T("Toggle voice prompts"), () => ToggleAsync(s => s.VoicePrompt, (x, v) => x.SetVoicePromptAsync(v)), () => _manager.State?.VoicePrompt != null),
            new("toggle_dual_connections", L.T("Toggle multipoint connection"), () => ToggleAsync(s => s.DualConnectionsEnabled, (x, v) => x.SetDualConnectionsAsync(v)), () => _manager.State?.DualConnectionsEnabled != null),
            new("refresh", L.T("Refresh device state"), () => _manager.RunAsync(s => s.RefreshAsync()), () => _manager.IsConnected),
            new("show_settings", L.T("Open settings window"), () => { _showSettings(); return Task.CompletedTask; }, () => true),
        ];
    }

    public AppAction? Find(string id) => All.FirstOrDefault(a => a.Id == id);

    public async Task<bool> RunAsync(string id)
    {
        var action = Find(id);
        if (action == null || !action.IsAvailable()) return false;
        try
        {
            await action.Run();
            return true;
        }
        catch (Exception e)
        {
            Log.Warn($"Action {id} failed: {e.Message}");
            return false;
        }
    }

    private bool HasModes() => _manager.State?.SoundModes != null;

    private Task SetModeAsync(byte mode) => _manager.RunAsync(s => s.SetAmbientModeAsync(mode));

    private Task CycleModeAsync()
    {
        var current = _manager.State?.SoundModes?.Ambient;
        if (current == null) return Task.CompletedTask;
        byte[] order = [SoundModesState.NoiseCanceling, SoundModesState.Transparency, SoundModesState.Normal];
        int index = Array.IndexOf(order, current.Value);
        return SetModeAsync(order[(index + 1) % order.Length]);
    }

    private bool HasEqualizer() => _manager.State?.Equalizer != null;

    private Task CycleEqualizerAsync(int direction)
    {
        var current = _manager.State?.Equalizer?.PresetId;
        if (current == null) return Task.CompletedTask;
        var ids = VSeries.Presets.Select(p => p.Id).ToList();
        int index = ids.IndexOf(current.Value);
        int next = index < 0 ? 0 : (index + direction + ids.Count) % ids.Count;
        return SetPresetAsync(ids[next]);
    }

    private Task SetPresetAsync(ushort id) => _manager.RunAsync(s => s.SetEqualizerAsync(id, null));

    private Task SetCustomAsync()
    {
        var bands = Config.Current.LastCustomEq ?? new short[8];
        return _manager.RunAsync(s => s.SetEqualizerAsync(VSeries.CustomPresetId, bands));
    }

    private Task ToggleGamingModeAsync() =>
        _manager.State?.GamingMode is bool current ? _manager.SetGamingModeAsync(!current) : Task.CompletedTask;

    private Task ToggleAsync(Func<DeviceState, bool?> get, Func<SoundcoreSession, bool, Task> set)
    {
        var state = _manager.State;
        if (state == null || get(state) is not { } value) return Task.CompletedTask;
        return _manager.RunAsync(s => set(s, !value));
    }
}
