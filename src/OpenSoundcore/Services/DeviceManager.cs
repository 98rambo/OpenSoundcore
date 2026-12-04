using Windows.Devices.Bluetooth;
using OpenSoundcore.Bluetooth;
using OpenSoundcore.Protocol;

namespace OpenSoundcore.Services;

public enum ConnectionStatus { NoDevice, Disconnected, Connecting, Connected }

/// <summary>
/// Owns the selected device, keeps the control connection alive (auto-connect / reconnect) and
/// exposes the current state to the UI. All events are raised on the UI thread.
/// </summary>
public sealed class DeviceManager : IDisposable
{
    private readonly SynchronizationContext _ui;
    private readonly bool _demo;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly System.Threading.Timer _pollTimer;

    private SoundcoreSession? _session;
    private BluetoothDevice? _btDevice;
    private CancellationTokenSource? _connectCts;
    private bool _userDisconnected;
    private int _failures;
    private DateTime _nextAttempt = DateTime.MinValue;
    private bool _disposed;

    public ConnectionStatus Status { get; private set; } = ConnectionStatus.NoDevice;
    public DeviceState? State { get; private set; }
    public string? LastError { get; private set; }
    public string DeviceName => _demo ? "soundcore V40i (demo)" : Config.Current.DeviceName ?? "";
    public ulong? DeviceAddress => _demo ? 0x189C2C000000UL : PairedDevice.ParseAddress(Config.Current.DeviceAddress);
    public bool IsDemo => _demo;
    public static bool DemoWithAnc { get; set; }
    public bool IsConnected => Status == ConnectionStatus.Connected && _session != null;

    /// <summary>Raised when status or state changes (UI thread).</summary>
    public event Action? Changed;
    /// <summary>Raised when the control connection is established (UI thread).</summary>
    public event Action? Connected;

    public DeviceManager(SynchronizationContext ui, bool demo)
    {
        _ui = ui;
        _demo = demo;
        _pollTimer = new System.Threading.Timer(_ => _ = PollAsync(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public void Start()
    {
        if (_demo || DeviceAddress != null)
        {
            SetStatus(ConnectionStatus.Disconnected);
            _ = AttachAndConnectAsync();
        }
        _pollTimer.Change(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(4));
    }

    public SoundcoreSession? Session => _session;

    // ------------------------------------------------------------------ device selection

    public async Task SelectDeviceAsync(PairedDevice device)
    {
        await DisconnectControlAsync(userInitiated: false);
        DetachBtDevice();
        Config.Update(c =>
        {
            c.DeviceAddress = device.AddressString;
            c.DeviceName = device.Name;
        });
        _userDisconnected = false;
        State = null;
        SetStatus(ConnectionStatus.Disconnected);
        await AttachAndConnectAsync();
    }

    public async Task ForgetDeviceAsync()
    {
        await DisconnectControlAsync(userInitiated: false);
        DetachBtDevice();
        Config.Update(c =>
        {
            c.DeviceAddress = null;
            c.DeviceName = null;
        });
        State = null;
        SetStatus(ConnectionStatus.NoDevice);
    }

    private async Task AttachAndConnectAsync()
    {
        if (!_demo) await AttachBtDeviceAsync();
        if (_demo || Config.Current.AutoConnect) await ConnectAsync(userInitiated: false);
    }

    private async Task AttachBtDeviceAsync()
    {
        var address = DeviceAddress;
        if (address == null || _btDevice != null) return;
        try
        {
            var device = await BluetoothDevice.FromBluetoothAddressAsync(address.Value);
            if (device == null)
            {
                Log.Warn($"Bluetooth device {PairedDevice.FormatAddress(address.Value)} not found");
                return;
            }
            _btDevice = device;
            _btDevice.ConnectionStatusChanged += OnBtConnectionStatusChanged;
            if (!string.IsNullOrEmpty(device.Name) && device.Name != Config.Current.DeviceName)
                Config.Update(c => c.DeviceName = device.Name);
        }
        catch (Exception e)
        {
            Log.Warn("Failed to open Bluetooth device: " + e.Message);
        }
    }

    private void DetachBtDevice()
    {
        if (_btDevice == null) return;
        _btDevice.ConnectionStatusChanged -= OnBtConnectionStatusChanged;
        _btDevice.Dispose();
        _btDevice = null;
    }

    private void OnBtConnectionStatusChanged(BluetoothDevice sender, object args)
    {
        bool connected = sender.ConnectionStatus == BluetoothConnectionStatus.Connected;
        Log.Info($"Bluetooth link is now {(connected ? "connected" : "disconnected")}");
        if (connected)
        {
            _userDisconnected = false;
            _failures = 0;
            _nextAttempt = DateTime.MinValue;
            if (Config.Current.AutoConnect)
                _ = Task.Delay(1500).ContinueWith(_ => ConnectAsync(userInitiated: false));
        }
        else
        {
            _ = DisconnectControlAsync(userInitiated: false);
        }
    }

    private async Task PollAsync()
    {
        if (_disposed || _demo || _session != null || Status == ConnectionStatus.Connecting) return;
        if (!Config.Current.AutoConnect || _userDisconnected) return;
        if (DeviceAddress == null) return;
        if (_btDevice == null) await AttachBtDeviceAsync();
        if (_btDevice?.ConnectionStatus != BluetoothConnectionStatus.Connected) return;
        if (DateTime.UtcNow < _nextAttempt) return;
        await ConnectAsync(userInitiated: false);
    }

    // ------------------------------------------------------------------ connect / disconnect

    public async Task ConnectAsync(bool userInitiated)
    {
        if (_disposed) return;
        if (userInitiated) _userDisconnected = false;
        if (!await _connectLock.WaitAsync(0)) return;
        try
        {
            if (_session != null) return;
            var address = DeviceAddress;
            if (address == null) return;

            if (!_demo)
            {
                await AttachBtDeviceAsync();
                if (_btDevice == null) throw new InvalidOperationException(L.T("The Bluetooth device was not found. Is it paired?"));
                if (_btDevice.ConnectionStatus != BluetoothConnectionStatus.Connected)
                {
                    if (!userInitiated) return;
                    // ask Windows to connect the audio profiles first
                    SetStatus(ConnectionStatus.Connecting);
                    await BtAudioControl.ConnectAsync(address.Value, DeviceName);
                    for (int i = 0; i < 20 && _btDevice.ConnectionStatus != BluetoothConnectionStatus.Connected; i++)
                        await Task.Delay(500);
                }
            }

            SetStatus(ConnectionStatus.Connecting);
            _connectCts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            IPacketTransport transport = _demo
                ? new DemoTransport(DemoWithAnc)
                : await RfcommLink.ConnectAsync(_btDevice!, _connectCts.Token);

            var session = new SoundcoreSession(transport, () => Config.Current.BatteryScale,
                () => Config.Current.Profile == "generic");
            session.StateChanged += OnSessionState;
            session.Closed += e => OnSessionClosed(session, e);
            await session.InitializeAsync(_connectCts.Token);
            await ApplyDefaultsAsync(session);

            _session = session;
            _failures = 0;
            LastError = null;
            var snapshot = session.Snapshot();
            Log.Info($"Connected to {DeviceName}: model {snapshot.ModelId}, firmware {snapshot.FirmwareLeft}/{snapshot.FirmwareRight}");
            Post(() =>
            {
                if (_session != session) return;
                State = snapshot;
                Status = ConnectionStatus.Connected;
                Changed?.Invoke();
                Connected?.Invoke();
            });
        }
        catch (Exception e)
        {
            _failures++;
            _nextAttempt = DateTime.UtcNow.AddSeconds(Math.Min(4 * Math.Pow(2, _failures - 1), 60));
            LastError = e.Message;
            Log.Warn($"Connection attempt failed ({_failures}): {e.Message}");
            _session?.Dispose();
            _session = null;
            SetStatus(ConnectionStatus.Disconnected);
            if (userInitiated) throw;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    /// <summary>Applies the "on connect" defaults chosen by the user (sound mode, EQ, gaming mode).</summary>
    private async Task ApplyDefaultsAsync(SoundcoreSession session)
    {
        var c = Config.Current;
        var state = session.Snapshot();
        var key = SupportKey;
        bool supportsModes = state.SoundModes != null;
        if (key != null && (!c.SoundModeSupport.TryGetValue(key, out var known) || known != supportsModes))
            Post(() => Config.Update(cfg => cfg.SoundModeSupport[key] = supportsModes));

        async Task Try(string what, Func<Task> action)
        {
            try
            {
                await action();
                Log.Info("Applied default " + what);
            }
            catch (Exception e)
            {
                Log.Warn($"Failed to apply default {what}: {e.Message}");
            }
        }

        if (supportsModes && SoundModeByte(c.DefaultSoundMode) is { } mode && state.SoundModes!.Ambient != mode)
            await Try("sound mode " + c.DefaultSoundMode, () => session.SetAmbientModeAsync(mode));

        if (c.DefaultEqPreset >= 0 && state.Equalizer != null)
        {
            var id = (ushort)c.DefaultEqPreset;
            if (id == VSeries.CustomPresetId)
                await Try("custom EQ", () => session.SetEqualizerAsync(id, c.LastCustomEq ?? new short[8]));
            else if (VSeries.FindPreset(id) != null && state.Equalizer.PresetId != id)
                await Try("EQ preset " + id, () => session.SetEqualizerAsync(id, null));
        }

        if (c.DefaultGamingMode is "on" or "off" && state.GamingMode != null)
        {
            bool wanted = c.DefaultGamingMode == "on";
            if (state.GamingMode != wanted) await Try("gaming mode", () => session.SetGamingModeAsync(wanted));
        }
    }

    public static byte? SoundModeByte(string name) => name switch
    {
        "NoiseCanceling" => SoundModesState.NoiseCanceling,
        "Transparency" => SoundModesState.Transparency,
        "Normal" => SoundModesState.Normal,
        _ => null,
    };

    /// <summary>null = unknown (never connected), otherwise whether the selected model has ANC modes.</summary>
    public bool? CurrentDeviceSupportsSoundModes
    {
        get
        {
            if (State != null) return State.SoundModes != null;
            var key = SupportKey;
            return key != null && Config.Current.SoundModeSupport.TryGetValue(key, out var v) ? v : null;
        }
    }

    /// <summary>Key under which per-device facts (e.g. ANC support) are remembered.</summary>
    private string? SupportKey => _demo ? (DemoWithAnc ? "demo-anc" : "demo") : Config.Current.DeviceAddress;

    /// <summary>Closes the control channel; optionally also disconnects the headphones from Windows.</summary>
    public async Task DisconnectAsync(bool disconnectAudio)
    {
        await DisconnectControlAsync(userInitiated: true);
        if (disconnectAudio && !_demo && DeviceAddress is { } address)
            await BtAudioControl.DisconnectAsync(address, DeviceName);
    }

    private Task DisconnectControlAsync(bool userInitiated)
    {
        if (userInitiated) _userDisconnected = true;
        _connectCts?.Cancel();
        var session = _session;
        _session = null;
        session?.Dispose();
        if (Status != ConnectionStatus.NoDevice) SetStatus(ConnectionStatus.Disconnected);
        return Task.CompletedTask;
    }

    public async Task ToggleConnectionAsync()
    {
        if (IsConnected) await DisconnectAsync(disconnectAudio: true);
        else await ConnectAsync(userInitiated: true);
    }

    public async Task ReconnectAsync()
    {
        await DisconnectControlAsync(userInitiated: false);
        await ConnectAsync(userInitiated: true);
    }

    private void OnSessionState(DeviceState state)
    {
        Post(() =>
        {
            if (_session == null) return;
            State = state;
            Changed?.Invoke();
        });
    }

    private void OnSessionClosed(SoundcoreSession session, Exception? error)
    {
        if (error != null) Log.Info("Control connection closed: " + error.Message);
        Post(() =>
        {
            if (_session != session) return;
            _session = null;
            SetStatus(ConnectionStatus.Disconnected);
        });
    }

    private void SetStatus(ConnectionStatus status)
    {
        Post(() =>
        {
            Status = status;
            if (status != ConnectionStatus.Connected && status != ConnectionStatus.Connecting) State = null;
            Changed?.Invoke();
        });
    }

    private void Post(Action action)
    {
        if (SynchronizationContext.Current == _ui) action();
        else _ui.Post(_ => action(), null);
    }

    /// <summary>Runs an action against the live session, reporting errors to the log. Returns false on failure.</summary>
    public async Task<bool> RunAsync(Func<SoundcoreSession, Task> action)
    {
        var session = _session;
        if (session == null) return false;
        try
        {
            await action(session);
            return true;
        }
        catch (Exception e)
        {
            LastError = e.Message;
            Log.Warn("Device command failed: " + e.Message);
            Post(() => Changed?.Invoke());
            return false;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _pollTimer.Dispose();
        _session?.Dispose();
        _session = null;
        DetachBtDevice();
    }
}
