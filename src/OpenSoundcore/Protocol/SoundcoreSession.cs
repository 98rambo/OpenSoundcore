using OpenSoundcore.Bluetooth;
using OpenSoundcore.Services;

namespace OpenSoundcore.Protocol;

public sealed class DeviceCommandException(string message) : Exception(message);

/// <summary>
/// One live control connection to a Soundcore device: packet I/O, request/response matching,
/// state tracking and the setters used by the UI.
/// </summary>
public sealed class SoundcoreSession : IDisposable
{
    private readonly IPacketTransport _transport;
    private readonly PacketStreamParser _parser = new();
    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private readonly object _stateLock = new();
    private readonly Func<BatteryScale> _batteryScale;
    private readonly Func<bool> _commonOnly;

    private DeviceState _state = new();
    private PendingRequest? _pending;
    private bool _disposed;

    public event Action<DeviceState>? StateChanged;
    public event Action<Exception?>? Closed;

    public SoundcoreSession(IPacketTransport transport, Func<BatteryScale> batteryScale, Func<bool> commonOnly)
    {
        _transport = transport;
        _batteryScale = batteryScale;
        _commonOnly = commonOnly;
        _parser.Warning += msg => Log.Warn("Parser: " + msg);
        _transport.DataReceived += OnData;
        _transport.Closed += e => Closed?.Invoke(e);
    }

    public DeviceState Snapshot()
    {
        lock (_stateLock) return _state.Clone();
    }

    // ------------------------------------------------------------------ lifecycle

    /// <summary>
    /// Reads the device state. <paramref name="onSoundModesKnown"/> runs as soon as the state and the noise
    /// canceling modes are known, before the optional requests below: models that ignore one of those take
    /// up to 3 s per request (retries), and the "on connect" sound mode should not wait for that.
    /// </summary>
    public async Task InitializeAsync(CancellationToken token, Func<Task>? onSoundModesKnown = null)
    {
        _transport.Start();
        var statePacket = await RequestAsync(Commands.RequestState, [], token: token);
        ApplyStatePacket(statePacket.Body);

        await RequestSoundModesAsync(token);
        if (onSoundModesKnown != null) await onSoundModesKnown();

        try
        {
            var charging = await RequestAsync(Commands.BatteryCharging, [], token: token);
            HandleCharging(charging.Body);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Info("Battery charging request failed: " + e.Message);
        }

        bool needSerial;
        lock (_stateLock) needSerial = _state.Serial == null || _state.FirmwareLeft == null;
        if (needSerial)
        {
            try
            {
                var serial = await RequestAsync(Commands.SerialAndFirmware, [], token: token);
                HandleSerialAndFirmware(serial.Body);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Log.Info("Serial/firmware request failed: " + e.Message);
            }
        }

        bool dual;
        lock (_stateLock) dual = _state.DualConnectionsEnabled == true;
        if (dual) await RefreshDualDevicesAsync(token);
        Publish();
    }

    private async Task RequestSoundModesAsync(CancellationToken token)
    {
        try
        {
            var modes = await RequestAsync(Commands.SoundModes, [], token: token);
            var parsed = SoundModesState.TryParse(modes.Body);
            Log.Info(parsed != null
                ? $"Sound modes supported: {Hex.Format(modes.Body)}"
                : $"Sound modes not supported (answer {Hex.Format(modes.Body)})");
            lock (_stateLock) _state.SoundModes = parsed;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Info("Sound modes are not supported: " + e.Message);
        }
    }

    public async Task RefreshAsync()
    {
        var statePacket = await RequestAsync(Commands.RequestState, []);
        ApplyStatePacket(statePacket.Body);
        bool dual;
        lock (_stateLock) dual = _state.DualConnectionsEnabled == true;
        if (dual) await RefreshDualDevicesAsync(CancellationToken.None);
        Publish();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _pending?.Fail(new ObjectDisposedException(nameof(SoundcoreSession)));
        _transport.Dispose();
    }

    // ------------------------------------------------------------------ packet I/O

    private void OnData(byte[] data)
    {
        List<InboundPacket> packets;
        lock (_parser) packets = _parser.Feed(data);
        foreach (var packet in packets)
        {
            PacketLog.Add(PacketDirection.In, packet.Raw, packet.Command);
            var pending = _pending;
            if (pending != null && pending.Command == packet.Command && pending.TryDeliver(packet)) continue;
            try
            {
                HandleUnsolicited(packet);
            }
            catch (Exception e)
            {
                Log.Warn($"Failed to handle packet {packet.Command}: {e.Message}");
            }
        }
    }

    private async Task SendRawAsync(Command command, byte[] body)
    {
        var bytes = PacketCodec.Encode(command, body);
        PacketLog.Add(PacketDirection.Out, bytes, command);
        await _transport.WriteAsync(bytes);
    }

    /// <summary>Sends a packet and waits for the device to answer with the same command (retries 3 times).</summary>
    public async Task<InboundPacket> RequestAsync(Command command, byte[] body, CancellationToken token = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _requestLock.WaitAsync(token);
        try
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                var pending = new PendingRequest(command, multi: false);
                _pending = pending;
                await SendRawAsync(command, body);
                var completed = await Task.WhenAny(pending.Task, Task.Delay(500 * attempt, token));
                if (completed == pending.Task)
                {
                    var packet = await pending.Task;
                    if (packet.IsRejected)
                        throw new DeviceCommandException($"The device rejected command {command}");
                    return packet;
                }
                token.ThrowIfCancellationRequested();
                Log.Info($"No response to {command}, attempt {attempt}");
            }
            throw new TimeoutException($"The device did not respond to command {command}");
        }
        finally
        {
            _pending = null;
            _requestLock.Release();
        }
    }

    /// <summary>Sends a request whose answer is split across several packets (dual connection list).</summary>
    private async Task<List<InboundPacket>> RequestMultiAsync(Command command, byte[] body, Func<InboundPacket, bool> isLast,
        CancellationToken token)
    {
        await _requestLock.WaitAsync(token);
        var packets = new List<InboundPacket>();
        try
        {
            var pending = new PendingRequest(command, multi: true);
            _pending = pending;
            await SendRawAsync(command, body);
            while (packets.Count < 20)
            {
                var next = pending.NextAsync();
                var completed = await Task.WhenAny(next, Task.Delay(2000, token));
                if (completed != next) break;
                var packet = await next;
                if (packet.IsRejected) break;
                packets.Add(packet);
                if (isLast(packet)) break;
            }
            return packets;
        }
        finally
        {
            _pending = null;
            _requestLock.Release();
        }
    }

    private async Task SendWithoutResponseAsync(Command command, byte[] body)
    {
        await _requestLock.WaitAsync();
        try { await SendRawAsync(command, body); }
        finally { _requestLock.Release(); }
    }

    // ------------------------------------------------------------------ inbound handling

    private void ApplyStatePacket(byte[] body)
    {
        var parsed = VSeries.ParseState(body, _batteryScale(), _commonOnly());
        lock (_stateLock)
        {
            // keep information that is not part of the state packet
            foreach (var (src, dst) in new[] { (_state.Left, parsed.Left), (_state.Right, parsed.Right) })
                if (dst != null && dst.Charging == null) dst.Charging = src?.Charging;
            if (parsed.Case == null) parsed.Case = _state.Case;
            parsed.DualDevices = _state.DualDevices;
            parsed.FirmwareLeft ??= _state.FirmwareLeft;
            parsed.FirmwareRight ??= _state.FirmwareRight;
            parsed.Serial ??= _state.Serial;
            parsed.ModelId ??= _state.ModelId;
            parsed.SoundModes = _state.SoundModes;
            if (parsed.GamingMode is bool gaming && gaming != _state.GamingMode)
                Log.Info($"Earbuds report gaming mode {(gaming ? "on" : "off")} (model {parsed.ModelId ?? "unknown"})");
            _state = parsed;
        }
        foreach (var note in parsed.ParseNotes) Log.Warn("State parser: " + note);
    }

    private void HandleUnsolicited(InboundPacket packet)
    {
        var c = packet.Command;
        var body = packet.Body;
        if (packet.IsRejected) return;

        if (c == Commands.RequestState && body.Length > 10)
        {
            ApplyStatePacket(body);
        }
        else if (c == Commands.TwsStatus && body.Length >= 2)
        {
            lock (_stateLock)
            {
                _state.HostDevice = body[0];
                _state.TwsConnected = body[1] == 1;
            }
        }
        else if (c == Commands.BatteryLevel && body.Length >= 2)
        {
            var scale = _batteryScale();
            lock (_stateLock)
            {
                _state.Left = Merge(_state.Left, BatteryInfo.FromRaw(body[0], scale));
                _state.Right = Merge(_state.Right, BatteryInfo.FromRaw(body[1], scale));
                if (body.Length >= 3 && body[2] != 0xFF && body[2] <= 10)
                    _state.Case = Merge(_state.Case, BatteryInfo.FromRaw(body[2], scale));
            }
        }
        else if (c == Commands.BatteryCharging && body.Length >= 2)
        {
            HandleCharging(body);
        }
        else if (c == Commands.SerialAndFirmware && body.Length >= 26)
        {
            HandleSerialAndFirmware(body);
        }
        else if (c == Commands.SoundModes && SoundModesState.TryParse(body) is { } modes)
        {
            lock (_stateLock)
            {
                if (_state.SoundModes == null) return; // device without ANC
                _state.SoundModes = modes;
            }
        }
        else if (c == Commands.VoicePromptUpdate && body.Length >= 1)
        {
            lock (_stateLock) _state.VoicePrompt = body[0] == 1;
        }
        else if (c == Commands.GamingModeUpdate && body.Length >= 1)
        {
            lock (_stateLock) _state.GamingMode = body[0] == 1;
        }
        else if (c == Commands.DualDevices && body.Length >= 2)
        {
            var devices = VSeries.ParseDualDevices(body, out _, out int index);
            lock (_stateLock)
            {
                if (index <= 1) _state.DualDevices = new List<DualDevice>();
                _state.DualDevices.AddRange(devices);
            }
        }
        else
        {
            return; // unknown packet, already logged
        }
        Publish();
    }

    private static BatteryInfo? Merge(BatteryInfo? old, BatteryInfo? fresh)
    {
        if (fresh == null) return old;
        fresh.Charging = old?.Charging;
        return fresh;
    }

    private void HandleCharging(byte[] body)
    {
        if (body.Length < 2) return;
        lock (_stateLock)
        {
            if (_state.Left != null) _state.Left.Charging = body[0] == 1;
            if (_state.Right != null) _state.Right.Charging = body[1] == 1;
        }
    }

    private void HandleSerialAndFirmware(byte[] body)
    {
        if (body.Length < 26) return;
        lock (_stateLock)
        {
            _state.FirmwareLeft = VSeries.ReadFirmware(body.AsSpan(0, 5)) ?? _state.FirmwareLeft;
            _state.FirmwareRight = VSeries.ReadFirmware(body.AsSpan(5, 5)) ?? _state.FirmwareRight;
            var serial = System.Text.Encoding.ASCII.GetString(body, 10, 16);
            if (serial.All(char.IsAsciiLetterOrDigit))
            {
                _state.Serial = serial;
                if (serial[..4].All(char.IsAsciiDigit)) _state.ModelId = "A" + serial[..4];
            }
        }
    }

    private void Publish()
    {
        if (_disposed) return;
        StateChanged?.Invoke(Snapshot());
    }

    private void Mutate(Action<DeviceState> change)
    {
        lock (_stateLock) change(_state);
        Publish();
    }

    // ------------------------------------------------------------------ setters

    public async Task SetEqualizerAsync(ushort presetId, IReadOnlyList<short>? customBands)
    {
        var bands = VSeries.FullBands(presetId, customBands);
        await RequestAsync(Commands.SetEqualizerWithDrc, VSeries.EqualizerBody(presetId, bands));
        Mutate(s =>
        {
            s.Equalizer ??= new EqualizerState();
            s.Equalizer.PresetId = presetId;
            s.Equalizer.Channel1 = bands;
            s.Equalizer.Channel2 = (short[])bands.Clone();
        });
    }

    public async Task SetAmbientModeAsync(byte ambient)
    {
        SoundModesState? current;
        lock (_stateLock) current = _state.SoundModes?.Clone();
        if (current == null) throw new InvalidOperationException("This model has no noise canceling modes");
        current.Ambient = ambient;
        await RequestAsync(Commands.SetSoundModes, current.ToBytes());
        Mutate(s => s.SoundModes = current);
    }

    public async Task SetButtonActionAsync(PressKind kind, ButtonSide side, byte action)
    {
        ButtonState? button;
        bool tws;
        lock (_stateLock)
        {
            button = _state.GetButton(kind, side)?.Clone();
            tws = _state.TwsConnected;
        }
        if (button == null) throw new InvalidOperationException("Button configuration is not available");
        byte raw = button.WithCurrentAction(tws, action);
        if (raw == button.Raw) return;
        await RequestAsync(Commands.SetButtonAction, [(byte)side, VSeries.ButtonId(kind), raw]);
        Mutate(s =>
        {
            var b = s.GetButton(kind, side);
            if (b != null) b.Raw = raw;
        });
    }

    public async Task ResetButtonsAsync()
    {
        await RequestAsync(Commands.ResetButtons, []);
        await Task.Delay(300);
        await RefreshAsync();
    }

    public async Task SetVoicePromptAsync(bool enabled)
    {
        await RequestAsync(Commands.SetVoicePrompt, [(byte)(enabled ? 1 : 0)]);
        Mutate(s => s.VoicePrompt = enabled);
    }

    public async Task SetGamingModeAsync(bool enabled)
    {
        Log.Info($"Setting gaming mode {(enabled ? "on" : "off")}, model {Snapshot().ModelId ?? "unknown"}");
        await RequestAsync(Commands.SetGamingMode, [(byte)(enabled ? 1 : 0)]);
        Mutate(s => s.GamingMode = enabled);
    }

    public async Task SetAutoPowerOffAsync(bool enabled, byte index)
    {
        await RequestAsync(Commands.SetAutoPowerOff, [(byte)(enabled ? 1 : 0), index]);
        Mutate(s => s.AutoPowerOff = new AutoPowerOffState { Enabled = enabled, Index = index });
    }

    public async Task SetVolumeBalanceAsync(int balance)
    {
        balance = Math.Clamp(balance, -6, 6);
        await RequestAsync(Commands.SetVolumeBalance, [(byte)(balance + 100)]);
        Mutate(s => s.VolumeBalance = balance);
    }

    public async Task SetDualConnectionsAsync(bool enabled)
    {
        await RequestAsync(Commands.SetDualConnections, [(byte)(enabled ? 1 : 0)]);
        Mutate(s =>
        {
            s.DualConnectionsEnabled = enabled;
            if (!enabled) s.DualDevices = new List<DualDevice>();
        });
        if (enabled)
        {
            await Task.Delay(300);
            await RefreshDualDevicesAsync(CancellationToken.None);
            Publish();
        }
    }

    public async Task RefreshDualDevicesAsync(CancellationToken token)
    {
        try
        {
            var packets = await RequestMultiAsync(Commands.DualDevices, [], p =>
            {
                VSeries.ParseDualDevices(p.Body, out int total, out int index);
                return index >= total;
            }, token);
            var devices = new List<DualDevice>();
            foreach (var p in packets) devices.AddRange(VSeries.ParseDualDevices(p.Body, out _, out _));
            lock (_stateLock) _state.DualDevices = devices;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Warn("Dual connection device list request failed: " + e.Message);
        }
    }

    public async Task DualConnectAsync(byte[] mac)
    {
        await SendWithoutResponseAsync(Commands.DualConnect, mac);
        await RefreshDualDevicesLaterAsync();
    }

    public async Task DualDisconnectAsync(byte[] mac)
    {
        await SendWithoutResponseAsync(Commands.DualDisconnect, mac);
        await RefreshDualDevicesLaterAsync();
    }

    public async Task DualForgetAsync(byte[] mac)
    {
        await RequestAsync(Commands.DualForget, mac);
        Mutate(s => s.DualDevices.RemoveAll(d => d.Mac.SequenceEqual(mac)));
    }

    private async Task RefreshDualDevicesLaterAsync()
    {
        await Task.Delay(2500);
        if (_disposed) return;
        await RefreshDualDevicesAsync(CancellationToken.None);
        Publish();
    }

    public async Task SetLightsAsync(LightsState target)
    {
        LightsState? current;
        lock (_stateLock) current = _state.Lights?.Clone();
        if (current == null) throw new InvalidOperationException("Lights are not available");
        if (current.Enabled != target.Enabled)
            await RequestAsync(Commands.SetLightsEnabled, [(byte)(target.Enabled ? 1 : 0)]);
        if (current.Brightness != target.Brightness)
            await RequestAsync(Commands.SetLightsBrightness, [Math.Clamp(target.Brightness, (byte)1, (byte)10)]);
        if (current.AutoOffMinutes != target.AutoOffMinutes)
            await RequestAsync(Commands.SetLightsAutoOff, [Math.Clamp(target.AutoOffMinutes, (byte)1, (byte)120)]);
        if (current.Mode != target.Mode)
            await RequestAsync(Commands.SetLightsMode, [target.Mode]);
        if (current.Red != target.Red || current.Green != target.Green || current.Blue != target.Blue)
            await RequestAsync(Commands.SetLightsColor, [target.Red, target.Green, target.Blue]);
        Mutate(s => s.Lights = target.Clone());
    }

    /// <summary>Diagnostics: send an arbitrary packet and return the answer (if any).</summary>
    public async Task<InboundPacket?> SendCustomAsync(Command command, byte[] body, bool expectResponse)
    {
        if (!expectResponse)
        {
            await SendWithoutResponseAsync(command, body);
            return null;
        }
        try
        {
            return await RequestAsync(command, body);
        }
        catch (DeviceCommandException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ pending request helper

    private sealed class PendingRequest(Command command, bool multi)
    {
        private readonly TaskCompletionSource<InboundPacket> _single = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly System.Threading.Channels.Channel<InboundPacket> _channel =
            System.Threading.Channels.Channel.CreateUnbounded<InboundPacket>();

        public Command Command { get; } = command;
        public Task<InboundPacket> Task => _single.Task;

        public bool TryDeliver(InboundPacket packet)
        {
            if (multi) return _channel.Writer.TryWrite(packet);
            return _single.TrySetResult(packet);
        }

        public Task<InboundPacket> NextAsync() => _channel.Reader.ReadAsync().AsTask();

        public void Fail(Exception e)
        {
            _single.TrySetException(e);
            _channel.Writer.TryComplete(e);
        }
    }
}
