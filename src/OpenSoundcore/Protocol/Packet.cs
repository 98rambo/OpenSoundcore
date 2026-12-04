// Soundcore RFCOMM packet framing.
// Protocol knowledge ported from OpenSCQ30 (https://github.com/Oppzippy/OpenSCQ30), GPL-3.0-or-later.
//
// Outbound: 08 EE 00 00 00 | cmd(2) | length u16 LE | body | checksum
// Inbound:  09 FF 00 00 ST | cmd(2) | length u16 LE | body | checksum
// "length" counts the whole packet including header and checksum. Checksum is a wrapping byte sum.
// ST is 01 for normal packets; the V40i answers unsupported requests with ST = 00 and an empty body.

using System.Globalization;
using System.Text;

namespace OpenSoundcore.Protocol;

public readonly record struct Command(byte Group, byte Id)
{
    public override string ToString() => $"{Group:X2} {Id:X2}";

    public static bool TryParse(string text, out Command command)
    {
        command = default;
        var bytes = Hex.TryParse(text);
        if (bytes is not { Length: 2 }) return false;
        command = new Command(bytes[0], bytes[1]);
        return true;
    }
}

public sealed class InboundPacket
{
    public required Command Command { get; init; }
    public required byte[] Body { get; init; }
    public required byte Status { get; init; }
    public required byte[] Raw { get; init; }

    /// <summary>Device rejected the request (unsupported command).</summary>
    public bool IsRejected => Status == 0x00;
}

public static class PacketCodec
{
    private static readonly byte[] OutboundPrefix = [0x08, 0xEE, 0x00, 0x00, 0x00];

    public static byte[] Encode(Command command, ReadOnlySpan<byte> body)
    {
        int length = 5 + 2 + 2 + body.Length + 1;
        var bytes = new byte[length];
        OutboundPrefix.CopyTo(bytes, 0);
        bytes[5] = command.Group;
        bytes[6] = command.Id;
        bytes[7] = (byte)(length & 0xFF);
        bytes[8] = (byte)(length >> 8);
        body.CopyTo(bytes.AsSpan(9));
        bytes[^1] = Checksum(bytes.AsSpan(0, length - 1));
        return bytes;
    }

    public static byte Checksum(ReadOnlySpan<byte> data)
    {
        byte sum = 0;
        foreach (var b in data) sum = unchecked((byte)(sum + b));
        return sum;
    }
}

/// <summary>Reassembles inbound packets from an RFCOMM byte stream.</summary>
public sealed class PacketStreamParser
{
    private const int MaxPacketLength = 8192;
    private readonly List<byte> _buffer = new();

    public event Action<string>? Warning;

    public List<InboundPacket> Feed(ReadOnlySpan<byte> data)
    {
        _buffer.AddRange(data.ToArray());
        var result = new List<InboundPacket>();

        while (true)
        {
            int start = FindHeader();
            if (start < 0)
            {
                // keep a possible partial header at the end of the buffer
                if (_buffer.Count > 3)
                {
                    Warning?.Invoke($"Dropping {_buffer.Count - 3} bytes without packet header");
                    _buffer.RemoveRange(0, _buffer.Count - 3);
                }
                break;
            }
            if (start > 0)
            {
                Warning?.Invoke($"Skipping {start} bytes before packet header");
                _buffer.RemoveRange(0, start);
            }
            if (_buffer.Count < 9) break;

            int length = _buffer[7] | (_buffer[8] << 8);
            if (length < 10 || length > MaxPacketLength)
            {
                Warning?.Invoke($"Invalid packet length {length}, resyncing");
                _buffer.RemoveAt(0);
                continue;
            }
            if (_buffer.Count < length) break;

            var raw = _buffer.GetRange(0, length).ToArray();
            byte expected = PacketCodec.Checksum(raw.AsSpan(0, length - 1));
            if (expected != raw[^1])
            {
                Warning?.Invoke($"Checksum mismatch in {Hex.Format(raw)}");
                _buffer.RemoveAt(0);
                continue;
            }
            _buffer.RemoveRange(0, length);
            result.Add(new InboundPacket
            {
                Command = new Command(raw[5], raw[6]),
                Status = raw[4],
                Body = raw[9..^1],
                Raw = raw,
            });
        }
        return result;
    }

    private int FindHeader()
    {
        for (int i = 0; i + 3 < _buffer.Count; i++)
        {
            if (_buffer[i] == 0x09 && _buffer[i + 1] == 0xFF && _buffer[i + 2] == 0x00 && _buffer[i + 3] == 0x00)
                return i;
        }
        return -1;
    }
}

public static class Hex
{
    public static string Format(ReadOnlySpan<byte> data)
    {
        if (data.IsEmpty) return "";
        var sb = new StringBuilder(data.Length * 3);
        for (int i = 0; i < data.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(data[i].ToString("X2", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    public static byte[]? TryParse(string text)
    {
        var clean = new StringBuilder();
        foreach (var c in text)
        {
            if (Uri.IsHexDigit(c)) clean.Append(c);
            else if (c is ' ' or '-' or ':' or ',' or '\t' or '\r' or '\n') continue;
            else return null;
        }
        if (clean.Length % 2 != 0) return null;
        try { return Convert.FromHexString(clean.ToString()); }
        catch (FormatException) { return null; }
    }
}
