using OpenSoundcore.Protocol;

namespace OpenSoundcore.Bluetooth;

/// <summary>
/// Fake device used by "--demo" mode. Answers like a soundcore V40i (data captured from a real device).
/// </summary>
public sealed class DemoTransport : IPacketTransport
{
    private readonly PacketStreamParserOutbound _outbound = new();
    private bool _disposed;

    private byte[] _state = Hex.TryParse(
        "00 01 08 09 30 30 2E 33 30 30 30 2E 33 30 33 38 37 38 44 45 4D 4F 30 30 30 30 30 30 30 30 " +
        // custom EQ curve (preset FE FE) so the demo shows something more interesting than a flat line
        "FF FF FF FF FF FF FE FE 9B 91 82 73 6E 7D 8C 96 78 78 9B 91 82 73 6E 7D 8C 96 78 78 09 " +
        "FF FF 63 66 FF FF FF FF FF FF FF FF FF FF FF 32 01 01 02 00 00 64 01 00 00 00 00 00 00 00 00 00 00 00 00")!;

    private static readonly byte[] DualDevices = BuildDualDevices();

    private readonly bool _withAnc;
    private byte[] _soundModes = [0x02, 0x01, 0x00, 0x00];

    public DemoTransport(bool withAnc) => _withAnc = withAnc;

    public event Action<byte[]>? DataReceived;
    public event Action<Exception?>? Closed;

    public void Start() { }

    public Task WriteAsync(byte[] data)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(DemoTransport));
        foreach (var (command, body) in _outbound.Feed(data))
        {
            var reply = Respond(command, body);
            if (reply == null) continue;
            _ = Task.Delay(40).ContinueWith(_ => { if (!_disposed) DataReceived?.Invoke(reply); });
        }
        return Task.CompletedTask;
    }

    private byte[]? Respond(Command c, byte[] body)
    {
        if (c == Commands.RequestState) return Inbound(c, _state);
        if (c == Commands.BatteryCharging) return Inbound(c, [0, 0]);
        if (c == Commands.BatteryLevel) return Inbound(c, [_state[2], _state[3], 0xFF]);
        if (c == Commands.SerialAndFirmware) return Inbound(c, _state[4..30]);
        if (c == Commands.DualDevices) return Inbound(c, DualDevices);
        // a real V40i answers with a 7-byte stub because it has no ANC
        if (c == Commands.SoundModes) return Inbound(c, _withAnc ? _soundModes : new byte[7]);
        if (c == Commands.SetSoundModes && _withAnc && body.Length == 4)
        {
            _soundModes = body;
            return Inbound(c, []);
        }
        if (c == Commands.DualConnect || c == Commands.DualDisconnect) return null;
        if (c.Id >= 0x80)
        {
            ApplySet(c, body);
            return Inbound(c, []);
        }
        return Inbound(c, [], status: 0x00); // unsupported
    }

    private void ApplySet(Command c, byte[] body)
    {
        var s = (byte[])_state.Clone();
        if (c == Commands.SetEqualizerWithDrc && body.Length >= 12)
        {
            s[36] = body[0]; s[37] = body[1];
            Array.Copy(body, 2, s, 38, 10);
            Array.Copy(body, 2, s, 48, 10);
        }
        else if (c == Commands.SetVoicePrompt) s[75] = body[0];
        else if (c == Commands.SetAutoPowerOff) { s[76] = body[0]; s[77] = body[1]; }
        else if (c == Commands.SetGamingMode) s[79] = body[0];
        else if (c == Commands.SetVolumeBalance) s[80] = body[0];
        else if (c == Commands.SetDualConnections) s[81] = body[0];
        else if (c == Commands.SetButtonAction && body.Length == 3)
        {
            for (int i = 0; i < 8; i++)
            {
                var (kind, side) = VSeries.ButtonOrder[i];
                if ((byte)side == body[0] && VSeries.ButtonId(kind) == body[1]) s[59 + i] = body[2];
            }
        }
        else if (c == Commands.ResetButtons)
        {
            byte[] defaults = [0xFF, 0xFF, 0x63, 0x66, 0xFF, 0xFF, 0xFF, 0xFF];
            Array.Copy(defaults, 0, s, 59, 8);
        }
        _state = s;
    }

    private static byte[] Inbound(Command c, byte[] body, byte status = 0x01)
    {
        int length = 10 + body.Length;
        var bytes = new byte[length];
        bytes[0] = 0x09; bytes[1] = 0xFF; bytes[4] = status;
        bytes[5] = c.Group; bytes[6] = c.Id;
        bytes[7] = (byte)length; bytes[8] = (byte)(length >> 8);
        body.CopyTo(bytes, 9);
        bytes[^1] = PacketCodec.Checksum(bytes.AsSpan(0, length - 1));
        return bytes;
    }

    private static byte[] BuildDualDevices()
    {
        var list = new List<byte> { 1, 1 };
        void Add(bool connected, byte[] mac, string name)
        {
            list.Add(0x28);
            list.Add((byte)(connected ? 1 : 0));
            list.AddRange(mac);
            var n = new byte[32];
            System.Text.Encoding.UTF8.GetBytes(name).AsSpan(0, Math.Min(32, name.Length)).CopyTo(n);
            list.AddRange(n);
        }
        Add(true, [0x02, 0x00, 0x00, 0x00, 0x00, 0x01], "DEMO-PC");
        Add(true, [0x02, 0x00, 0x00, 0x00, 0x00, 0x02], "Phone");
        Add(false, [0x02, 0x00, 0x00, 0x00, 0x00, 0x03], "Laptop");
        return list.ToArray();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Closed?.Invoke(null);
    }

    /// <summary>Minimal parser for outbound (08 EE ...) packets.</summary>
    private sealed class PacketStreamParserOutbound
    {
        public IEnumerable<(Command, byte[])> Feed(byte[] data)
        {
            int pos = 0;
            while (pos + 10 <= data.Length)
            {
                int length = data[pos + 7] | (data[pos + 8] << 8);
                if (length < 10 || pos + length > data.Length) yield break;
                yield return (new Command(data[pos + 5], data[pos + 6]), data[(pos + 9)..(pos + length - 1)]);
                pos += length;
            }
        }
    }
}
