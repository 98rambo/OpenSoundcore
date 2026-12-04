using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Rfcomm;
using Windows.Devices.Enumeration;
using Windows.Networking.Sockets;
using Windows.Storage.Streams;
using OpenSoundcore.Services;

namespace OpenSoundcore.Bluetooth;

/// <summary>Byte transport used by <see cref="Protocol.SoundcoreSession"/>.</summary>
public interface IPacketTransport : IDisposable
{
    event Action<byte[]>? DataReceived;
    event Action<Exception?>? Closed;
    void Start();
    Task WriteAsync(byte[] data);
}

public sealed record PairedDevice(string Name, ulong Address, bool Connected, string Id)
{
    public string AddressString => FormatAddress(Address);
    public bool LooksLikeSoundcore => Name.Contains("soundcore", StringComparison.OrdinalIgnoreCase);

    public static string FormatAddress(ulong address) =>
        string.Join(":", Enumerable.Range(0, 6).Select(i => ((address >> (8 * (5 - i))) & 0xFF).ToString("X2")));

    public static ulong? ParseAddress(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var hex = text.Replace(":", "").Replace("-", "").Trim();
        return ulong.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : null;
    }
}

public static class BluetoothDirectory
{
    public static async Task<List<PairedDevice>> GetPairedDevicesAsync()
    {
        var result = new List<PairedDevice>();
        var infos = await DeviceInformation.FindAllAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true));
        foreach (var info in infos)
        {
            try
            {
                using var device = await BluetoothDevice.FromIdAsync(info.Id);
                if (device == null) continue;
                result.Add(new PairedDevice(device.Name, device.BluetoothAddress,
                    device.ConnectionStatus == BluetoothConnectionStatus.Connected, info.Id));
            }
            catch (Exception e)
            {
                Log.Warn($"Skipping paired device {info.Name}: {e.Message}");
            }
        }
        return result
            .OrderByDescending(d => d.LooksLikeSoundcore)
            .ThenByDescending(d => d.Connected)
            .ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }
}

/// <summary>RFCOMM connection to the vendor service of a Soundcore device.</summary>
public sealed class RfcommLink : IPacketTransport
{
    // Soundcore vendor service: 0cf12d31-fac3-4553-bd80-d6832e7xxxxx (last digits = model, e.g. ...7b3878)
    private const string VendorUuidPrefix = "0cf12d31-fac3-4553-bd80-d6832e7";
    private static readonly Guid SerialPortUuid = new("00001101-0000-1000-8000-00805f9b34fb");

    private readonly StreamSocket _socket;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _closed;

    public event Action<byte[]>? DataReceived;
    public event Action<Exception?>? Closed;

    public Guid ServiceUuid { get; }

    private RfcommLink(StreamSocket socket, Guid serviceUuid)
    {
        _socket = socket;
        ServiceUuid = serviceUuid;
    }

    public static async Task<RfcommLink> ConnectAsync(BluetoothDevice device, CancellationToken token)
    {
        // The cached SDP record (saved by Windows when the device was paired) is available instantly. An
        // uncached lookup asks the headphones over the air and can take seconds right after they connect,
        // which delays the "on connect" defaults, so it is only used when the cached record doesn't work.
        var (cached, _) = await FindServiceAsync(device, BluetoothCacheMode.Cached, token);
        if (cached != null)
        {
            try
            {
                return await OpenAsync(cached, token);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Log.Info($"Connecting via the cached RFCOMM record failed, refreshing it: {e.Message}");
            }
        }

        var (fresh, error) = await FindServiceAsync(device, BluetoothCacheMode.Uncached, token);
        if (fresh == null)
            throw new InvalidOperationException(error ?? "The device does not expose a Soundcore RFCOMM service");
        return await OpenAsync(fresh, token);
    }

    private static async Task<(RfcommDeviceService? Service, string? Error)> FindServiceAsync(
        BluetoothDevice device, BluetoothCacheMode mode, CancellationToken token)
    {
        RfcommDeviceServicesResult services;
        try
        {
            services = await device.GetRfcommServicesAsync(mode).AsTask(token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Log.Warn($"{mode} RFCOMM lookup failed: {e.Message}");
            return (null, $"RFCOMM service lookup failed: {e.Message}");
        }
        if (services.Error != BluetoothError.Success)
        {
            Log.Info($"{mode} RFCOMM lookup failed: {services.Error}");
            return (null, $"RFCOMM service lookup failed: {services.Error}");
        }

        var list = services.Services.ToList();
        Log.Info($"RFCOMM services ({mode}): " + string.Join(", ", list.Select(s => s.ServiceId.Uuid)));
        var service = list.FirstOrDefault(s => s.ServiceId.Uuid.ToString().StartsWith(VendorUuidPrefix, StringComparison.OrdinalIgnoreCase))
                      ?? list.FirstOrDefault(s => s.ServiceId.Uuid == SerialPortUuid);
        return (service, null);
    }

    private static async Task<RfcommLink> OpenAsync(RfcommDeviceService service, CancellationToken token)
    {
        var socket = new StreamSocket();
        try
        {
            await socket.ConnectAsync(service.ConnectionHostName, service.ConnectionServiceName,
                SocketProtectionLevel.BluetoothEncryptionAllowNullAuthentication).AsTask(token);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
        Log.Info($"RFCOMM connected to service {service.ServiceId.Uuid}");
        return new RfcommLink(socket, service.ServiceId.Uuid);
    }

    public void Start() => _ = Task.Run(ReadLoopAsync);

    private async Task ReadLoopAsync()
    {
        Exception? error = null;
        try
        {
            var buffer = new Windows.Storage.Streams.Buffer(4096);
            while (!_cts.IsCancellationRequested)
            {
                var result = await _socket.InputStream.ReadAsync(buffer, buffer.Capacity, InputStreamOptions.Partial)
                    .AsTask(_cts.Token);
                if (result.Length == 0) break; // remote closed
                var bytes = new byte[result.Length];
                using (var reader = DataReader.FromBuffer(result)) reader.ReadBytes(bytes);
                DataReceived?.Invoke(bytes);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { error = e; }
        FireClosed(error);
    }

    public async Task WriteAsync(byte[] data)
    {
        await _writeLock.WaitAsync();
        try
        {
            using var writer = new DataWriter();
            writer.WriteBytes(data);
            await _socket.OutputStream.WriteAsync(writer.DetachBuffer());
            await _socket.OutputStream.FlushAsync();
        }
        catch (Exception e)
        {
            FireClosed(e);
            throw;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private void FireClosed(Exception? error)
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1) return;
        Closed?.Invoke(error);
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _socket.Dispose(); } catch { /* ignore */ }
        FireClosed(null);
    }
}
