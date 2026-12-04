using System.Collections.Concurrent;
using System.Text;
using OpenSoundcore.Protocol;

namespace OpenSoundcore.Services;

public static class AppPaths
{
    public static string DataDir { get; } = InitDataDir();
    public static string ConfigFile => Path.Combine(DataDir, "config.json");
    public static string LogFile => Path.Combine(DataDir, "OpenSoundcore.log");

    private static string InitDataDir()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenSoundcore");
        Directory.CreateDirectory(dir);
        return dir;
    }
}

/// <summary>Tiny thread-safe file logger with an in-memory tail for the diagnostics page.</summary>
public static class Log
{
    private static readonly object Sync = new();
    private static readonly Queue<string> Tail = new();
    private const int TailSize = 500;
    private static bool _rotated;

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? e = null) => Write("ERROR", e == null ? message : $"{message}: {e}");

    public static string[] GetTail()
    {
        lock (Sync) return Tail.ToArray();
    }

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
        lock (Sync)
        {
            Tail.Enqueue(line);
            while (Tail.Count > TailSize) Tail.Dequeue();
            try
            {
                if (!_rotated)
                {
                    _rotated = true;
                    var info = new FileInfo(AppPaths.LogFile);
                    if (info.Exists && info.Length > 2_000_000)
                        File.Move(AppPaths.LogFile, AppPaths.LogFile + ".old", overwrite: true);
                }
                File.AppendAllText(AppPaths.LogFile, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // logging must never crash the app
            }
        }
        System.Diagnostics.Debug.WriteLine(line);
    }
}

public enum PacketDirection { In, Out }

public sealed record PacketLogEntry(DateTime Time, PacketDirection Direction, Command Command, byte[] Raw)
{
    public override string ToString() =>
        $"{Time:HH:mm:ss.fff} {(Direction == PacketDirection.In ? "<<" : ">>")} [{Command}] {Hex.Format(Raw)}";
}

/// <summary>Ring buffer of raw packets exchanged with the device (diagnostics / bug reports).</summary>
public static class PacketLog
{
    private static readonly ConcurrentQueue<PacketLogEntry> Entries = new();
    private const int Capacity = 2000;

    public static event Action<PacketLogEntry>? Added;

    public static void Add(PacketDirection direction, byte[] raw, Command command)
    {
        var entry = new PacketLogEntry(DateTime.Now, direction, command, raw);
        Entries.Enqueue(entry);
        while (Entries.Count > Capacity && Entries.TryDequeue(out _)) { }
        Added?.Invoke(entry);
    }

    public static PacketLogEntry[] Snapshot() => Entries.ToArray();

    public static void Clear()
    {
        while (Entries.TryDequeue(out _)) { }
    }
}
