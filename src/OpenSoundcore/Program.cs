using OpenSoundcore.Bluetooth;
using OpenSoundcore.Services;
using OpenSoundcore.UI;

namespace OpenSoundcore;

internal static class Program
{
    private const string MutexName = "OpenSoundcore.SingleInstance";
    private const string ShowEventName = "OpenSoundcore.ShowSettings";

    [STAThread]
    private static void Main(string[] args)
    {
        // the --screenshots diagnostic mode runs next to a normal instance without touching it
        bool diagnostic = args.Contains("--screenshots");
        using var mutex = new Mutex(!diagnostic, diagnostic ? MutexName + ".Diagnostic." + Environment.ProcessId : MutexName, out bool firstInstance);
        if (!diagnostic && !firstInstance)
        {
            // another copy is running: ask it to show its window
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); }
            catch { /* ignore */ }
            return;
        }

        // optional overrides: --lang en|ru, --theme system|light|dark, --device <MAC>, --screenshots <dir>
        string? Arg(string name)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
        }

        Config.Load();
        L.Init(Arg("--lang") ?? Config.Current.Language);
        Log.Info($"OpenSoundcore {Application.ProductVersion} starting ({Environment.OSVersion})");

        Application.ThreadException += (_, e) => Log.Error("UI exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Warn("Unobserved task exception: " + e.Exception.GetBaseException().Message);
            e.SetObserved();
        };

        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
#pragma warning disable WFO5001
        Application.SetColorMode((Arg("--theme") ?? Config.Current.Theme) switch
        {
            "dark" => SystemColorMode.Dark,
            "light" => SystemColorMode.Classic,
            _ => SystemColorMode.System,
        });
#pragma warning restore WFO5001

        if (PairedDevice.ParseAddress(Arg("--device")) is { } device)
            Config.Current.DeviceAddress = PairedDevice.FormatAddress(device);
        string? screenshots = Arg("--screenshots");
        bool demo = args.Contains("--demo") || args.Contains("--demo-anc") || (screenshots != null && Arg("--device") == null);
        DeviceManager.DemoWithAnc = args.Contains("--demo-anc");
        bool minimized = args.Contains("--minimized");

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, screenshots == null ? ShowEventName : null);
        using var context = new TrayAppContext(demo, minimized, showEvent, screenshots);
        Application.Run(context);
        Log.Info("OpenSoundcore exited");
    }
}

/// <summary>Application lifetime: lives in the tray, the settings window is created on demand.</summary>
internal sealed class TrayAppContext : ApplicationContext
{
    private readonly DeviceManager _manager;
    private readonly AppActions _actions;
    private readonly TrayController _tray;
    private readonly HotkeyService _hotkeys;
    private readonly HttpRemote _http;
    private readonly AppServices _services;
    private readonly RegisteredWaitHandle _showWait;
    private readonly Control _invoker;
    private MainForm? _form;

    public TrayAppContext(bool demo, bool minimized, EventWaitHandle showEvent, string? screenshots = null)
    {
        _invoker = new Control();
        _invoker.CreateControl();
        var ui = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        _manager = new DeviceManager(ui, demo);
        _actions = new AppActions(_manager, ShowSettings);
        _hotkeys = new HotkeyService(id => _ = _actions.RunAsync(id));
        _http = new HttpRemote(_actions, _manager, ui);
        _tray = new TrayController(_manager, _actions, ShowSettings, ExitApp);
        _services = new AppServices
        {
            Manager = _manager,
            Actions = _actions,
            Hotkeys = _hotkeys,
            Http = _http,
            Notify = (title, text) => _tray.ShowNotification(title, text),
            Exit = ExitApp,
        };

        if (screenshots == null)
        {
            _hotkeys.Apply();
            _http.Apply();
            try { Autostart.Refresh(); } catch (Exception e) { Log.Warn("Autostart refresh failed: " + e.Message); }
        }

        _showWait = ThreadPool.RegisterWaitForSingleObject(showEvent,
            (_, _) => _invoker.BeginInvoke(ShowSettings), null, Timeout.Infinite, executeOnlyOnce: false);

        _manager.Start();

        if (screenshots != null)
        {
            _ = CaptureScreenshotsAsync(screenshots);
            return;
        }

        bool firstRun = !Config.Current.FirstRunDone;
        if (firstRun) Config.Update(c => c.FirstRunDone = true);
        if (!minimized && (firstRun || _manager.DeviceAddress == null || demo)) ShowSettings();
    }

    /// <summary>Diagnostic mode: renders every settings page and the tray icons to PNG files, then exits.</summary>
    private async Task CaptureScreenshotsAsync(string directory)
    {
        await Task.Yield(); // continue inside the message loop, so ExitApp can always end it
        try
        {
            _form = new MainForm(_services)
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-20000, -20000),
                ShowInTaskbar = false,
            };
            _form.Show();
            for (int i = 0; i < 300 && _manager.Status != ConnectionStatus.Connected; i++) await Task.Delay(100);
            Log.Info($"Screenshots: status {_manager.Status}" + (_manager.LastError is { } error ? $", last error: {error}" : ""));
            await Task.Delay(500);
            await _form.CaptureAllPagesAsync(directory);
            _tray.SaveMenuSnapshot(Path.Combine(directory, "tray-menu.png"));

            foreach (var (name, visual, battery, charging) in new (string, TrayVisual, int?, bool)[]
            {
                ("connected-80", TrayVisual.Connected, 80, false),
                ("connected-15", TrayVisual.Connected, 15, false),
                ("charging-50", TrayVisual.Connected, 50, true),
                ("connecting", TrayVisual.Connecting, null, false),
                ("disconnected", TrayVisual.Disconnected, null, false),
                ("nodevice", TrayVisual.NoDevice, null, false),
            })
            {
                using var icon = IconFactory.TrayIcon(visual, battery, charging);
                using var bitmap = icon.ToBitmap();
                bitmap.Save(Path.Combine(directory, $"tray-{name}.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            using (var number = IconFactory.NumberIcon(90))
            using (var bitmap = number.ToBitmap())
                bitmap.Save(Path.Combine(directory, "tray-number-90.png"), System.Drawing.Imaging.ImageFormat.Png);
            if (!_manager.IsDemo && _manager.DeviceAddress is { } address)
                Log.Info("Audio filters: " + string.Join(" | ", BtAudioControl.FindFilters(address, _manager.DeviceName)));
            Log.Info("Screenshots saved to " + directory);
        }
        catch (Exception e)
        {
            Log.Error("Screenshots failed", e);
        }
        finally
        {
            ExitApp();
        }
    }

    private void ShowSettings()
    {
        if (_form == null || _form.IsDisposed)
        {
            _form = new MainForm(_services);
        }
        if (!_form.Visible) _form.Show();
        if (_form.WindowState == FormWindowState.Minimized) _form.WindowState = FormWindowState.Normal;
        _form.Activate();
        _form.BringToFront();
    }

    private void ExitApp()
    {
        _showWait.Unregister(null);
        _tray.Dispose();
        _hotkeys.Dispose();
        _http.Dispose();
        _manager.Dispose();
        if (_form is { IsDisposed: false })
        {
            _form.Hide();
            _form.Dispose();
        }
        ExitThread();
    }
}
