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
    /// <summary>Pause between Windows reporting the Bluetooth link and the first control connection attempt.</summary>
    private static readonly TimeSpan LinkSettleDelay = TimeSpan.FromMilliseconds(500);
    /// <summary>For this long after the link comes up, failed attempts are retried every <see cref="FastRetryInterval"/>.</summary>
    private static readonly TimeSpan FastRetryWindow = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan FastRetryInterval = TimeSpan.FromSeconds(1);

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
    private DateTime? _linkUpAt;
    /// <summary>Set while <see cref="SetGamingModeAsync"/> reconnects: the requested value replaces the on-connect default.</summary>
    private volatile bool _skipGamingDefault;
    private int _linkGeneration;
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
        int generation = Interlocked.Increment(ref _linkGeneration);
        if (connected)
        {
            _userDisconnected = false;
            _failures = 0;
            _nextAttempt = DateTime.MinValue;
            _linkUpAt = DateTime.UtcNow;
            if (Config.Current.AutoConnect) _ = ConnectAfterLinkUpAsync(generation);
        }
        else
        {
            _linkUpAt = null;
            _ = DisconnectControlAsync(userInitiated: false);
        }
    }

    /// <summary>
    /// The headphones have just connected to Windows. Their control channel often isn't ready in the
    /// first second, so failed attempts are retried every second for a while instead of going through
    /// the regular back-off (4 s, 8 s, 16 s...), which used to delay the "on connect" defaults.
    /// </summary>
    private async Task ConnectAfterLinkUpAsync(int generation)
    {
        await Task.Delay(LinkSettleDelay);
        var deadline = DateTime.UtcNow + FastRetryWindow;
        bool Current() => generation == Volatile.Read(ref _linkGeneration) && !_disposed && !_userDisconnected
                          && Config.Current.AutoConnect;
        while (Current() && _session == null && DateTime.UtcNow < deadline)
        {
            await ConnectAsync(userInitiated: false);
            if (_session != null) return;
            await Task.Delay(FastRetryInterval);
        }
        if (Current() && _session == null)
        {
            // still nothing: let the poll timer take over, starting from the first back-off step
            _failures = 1;
            _nextAttempt = DateTime.UtcNow.AddSeconds(4);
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
            await session.InitializeAsync(_connectCts.Token, () => ApplyDefaultSoundModeAsync(session));
            await ApplyOtherDefaultsAsync(session);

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

    /// <summary>
    /// Applies the "on connect" noise canceling mode. Called by the session as soon as the modes are known,
    /// before the rest of the state is loaded, because the headphones start in their own mode and the user
    /// hears it until this runs.
    /// </summary>
    private async Task ApplyDefaultSoundModeAsync(SoundcoreSession session)
    {
        var c = Config.Current;
        var state = session.Snapshot();
        var key = SupportKey;
        bool supportsModes = state.SoundModes != null;
        if (key != null && (!c.SoundModeSupport.TryGetValue(key, out var known) || known != supportsModes))
            Post(() => Config.Update(cfg => cfg.SoundModeSupport[key] = supportsModes));

        if (supportsModes && SoundModeByte(c.DefaultSoundMode) is { } mode && state.SoundModes!.Ambient != mode)
            await TryApplyDefaultAsync("sound mode " + c.DefaultSoundMode, () => session.SetAmbientModeAsync(mode));
    }

    /// <summary>Applies the remaining "on connect" defaults (EQ, gaming mode) once the session is fully loaded.</summary>
    private async Task ApplyOtherDefaultsAsync(SoundcoreSession session)
    {
        var c = Config.Current;
        var state = session.Snapshot();

        if (c.DefaultEqPreset >= 0 && state.Equalizer != null)
        {
            var id = (ushort)c.DefaultEqPreset;
            if (id == VSeries.CustomPresetId)
                await TryApplyDefaultAsync("custom EQ", () => session.SetEqualizerAsync(id, c.LastCustomEq ?? new short[8]));
            else if (VSeries.FindPreset(id) != null && state.Equalizer.PresetId != id)
                await TryApplyDefaultAsync("EQ preset " + id, () => session.SetEqualizerAsync(id, null));
        }

        if (!_skipGamingDefault && c.DefaultGamingMode is "on" or "off" && state.GamingMode != null)
        {
            bool wanted = c.DefaultGamingMode == "on";
            if (state.GamingMode != wanted) await TryApplyDefaultAsync("gaming mode", () => session.SetGamingModeAsync(wanted));
        }
    }

    private async Task TryApplyDefaultAsync(string what, Func<Task> action)
    {
        try
        {
            await action();
            // the delay since the link came up is what the user perceives, so log it for bug reports
            var since = _linkUpAt is { } up ? $" ({(DateTime.UtcNow - up).TotalSeconds:0.0} s after the Bluetooth link came up)" : "";
            Log.Info($"Applied default {what}{since}");
        }
        catch (Exception e)
        {
            Log.Warn($"Failed to apply default {what}: {e.Message}");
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

    /// <summary>
    /// Turns gaming mode on or off (settings window, tray, hotkeys, HTTP). For models that only honour the
    /// change on a fresh control connection (<see cref="VSeries.GamingModeNeedsFreshConnection"/>) the
    /// connection is reopened first, which takes about a second, exactly like "Apply now" on the
    /// "On connect" page. The on-connect defaults run during the reconnect, and this value is sent last.
    /// </summary>
    public async Task<bool> SetGamingModeAsync(bool enabled)
    {
        if (!_demo && _session is { } current && VSeries.GamingModeNeedsFreshConnection(current.Snapshot().ModelId))
        {
            _skipGamingDefault = true;
            try
            {
                await ReconnectAsync();
            }
            catch (Exception e)
            {
                LastError = e.Message;
                Log.Warn("Reconnect before changing gaming mode failed: " + e.Message);
                Post(() => Changed?.Invoke());
                return false;
            }
            finally
            {
                _skipGamingDefault = false;
            }
        }
        bool ok = await RunAsync(s => s.SetGamingModeAsync(enabled));
        if (ok) Log.Info($"Gaming mode turned {(enabled ? "on" : "off")}");
        return ok;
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
