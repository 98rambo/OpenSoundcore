using System.Drawing.Drawing2D;
using OpenSoundcore.Services;
using OpenSoundcore.UI.Controls;
using OpenSoundcore.UI.Pages;

namespace OpenSoundcore.UI;

/// <summary>Settings window: navigation on the left, page on the right, device header on top.</summary>
public sealed class MainForm : Form
{
    private readonly AppServices _app;
    private readonly ListBox _nav;
    private readonly Panel _content;
    private readonly Label _deviceLabel;
    private readonly Label _statusLabel;
    private readonly BatteryStrip _battery;
    private readonly Button _connectButton;
    private readonly List<NavEntry> _entries = new();
    private readonly System.Windows.Forms.Timer _errorTimer = new() { Interval = 6000 };
    private PageBase? _current;
    private string? _error;

    private sealed record NavEntry(string Title, PageBase? Page);

    public MainForm(AppServices app)
    {
        _app = app;
        Text = "OpenSoundcore";
        Icon = IconFactory.AppIcon;
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(LogicalToDeviceUnits(940), LogicalToDeviceUnits(660));
        MinimumSize = new Size(LogicalToDeviceUnits(760), LogicalToDeviceUnits(520));
        BackColor = Theme.Window;
        ForeColor = Theme.Text;

        // ---- navigation
        var sidebar = new Panel { Dock = DockStyle.Left, Width = LogicalToDeviceUnits(220), BackColor = Theme.Sidebar, Padding = new Padding(8) };
        var logo = new Panel { Dock = DockStyle.Top, Height = LogicalToDeviceUnits(56), BackColor = Theme.Sidebar };
        logo.Paint += PaintLogo;
        _nav = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            DrawMode = DrawMode.OwnerDrawVariable,
            BackColor = Theme.Sidebar,
            ForeColor = Theme.Text,
            IntegralHeight = false,
        };
        _nav.MeasureItem += (_, e) => e.ItemHeight = LogicalToDeviceUnits(_entries[e.Index].Page == null ? 34 : 36);
        _nav.DrawItem += DrawNavItem;
        _nav.SelectedIndexChanged += (_, _) => OnNavSelected();
        sidebar.Controls.Add(_nav);
        sidebar.Controls.Add(logo);

        // ---- header
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = LogicalToDeviceUnits(86),
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(LogicalToDeviceUnits(28), LogicalToDeviceUnits(14), LogicalToDeviceUnits(20), LogicalToDeviceUnits(6)),
            BackColor = Theme.Window,
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
        header.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
        _deviceLabel = new Label
        {
            AutoSize = true,
            Font = new Font("Segoe UI Semibold", 15f),
            ForeColor = Theme.Text,
            Anchor = AnchorStyles.Left | AnchorStyles.Bottom,
        };
        _statusLabel = new Label { AutoSize = true, ForeColor = Theme.SubtleText, Anchor = AnchorStyles.Left | AnchorStyles.Top };
        _battery = new BatteryStrip { Anchor = AnchorStyles.Right, Height = LogicalToDeviceUnits(30) };
        _connectButton = new Button { AutoSize = true, Anchor = AnchorStyles.Right, Padding = new Padding(10, 2, 10, 2) };
        _connectButton.Click += async (_, _) => await OnConnectClickAsync();
        header.Controls.Add(_deviceLabel, 0, 0);
        header.Controls.Add(_battery, 1, 0);
        header.Controls.Add(_statusLabel, 0, 1);
        header.Controls.Add(_connectButton, 1, 1);

        var separator = new Panel { Dock = DockStyle.Top, Height = 1, BackColor = Theme.Border };
        _content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Window };

        Controls.Add(_content);
        Controls.Add(separator);
        Controls.Add(header);
        Controls.Add(sidebar);

        // ---- pages
        AddHeader(L.T("Headphones"));
        AddPage(new OverviewPage(app));
        AddPage(new SoundPage(app));
        AddPage(new GesturesPage(app));
        AddPage(new MultipointPage(app));
        AddPage(new OtherPage(app));
        AddPage(new DefaultsPage(app));
        AddHeader(L.T("Application"));
        AddPage(new InterfacePage(app));
        AddPage(new TrayBatteryPage(app));
        AddPage(new HotkeysPage(app));
        AddPage(new RemotePage(app));
        AddPage(new DiagnosticsPage(app));
        AddPage(new AboutPage(app));

        _app.Manager.Changed += OnManagerChanged;
        _errorTimer.Tick += (_, _) =>
        {
            _error = null;
            _errorTimer.Stop();
            UpdateHeader();
        };
        UpdateHeader();
        ShowPage(typeof(OverviewPage));
    }

    private void AddHeader(string title)
    {
        _entries.Add(new NavEntry(title, null));
        _nav.Items.Add(title);
    }

    private void AddPage(PageBase page)
    {
        page.Dock = DockStyle.Fill;
        page.Visible = false;
        _content.Controls.Add(page);
        _entries.Add(new NavEntry(page.Title, page));
        _nav.Items.Add(page.Title);
    }

    public void ShowPage(Type pageType)
    {
        int index = _entries.FindIndex(e => e.Page?.GetType() == pageType);
        if (index >= 0) _nav.SelectedIndex = index;
    }

    private void OnNavSelected()
    {
        int index = _nav.SelectedIndex;
        if (index < 0) return;
        if (_entries[index].Page == null)
        {
            // headers are not selectable
            _nav.SelectedIndex = Math.Min(index + 1, _entries.Count - 1);
            return;
        }
        var page = _entries[index].Page!;
        if (_current == page) return;
        _content.SuspendLayout();
        if (_current != null) _current.Visible = false;
        _current = page;
        page.Visible = true;
        page.RefreshPage();
        _content.ResumeLayout();
        _nav.Invalidate();
    }

    /// <summary>Saves a PNG of every page (used by the --screenshots diagnostic flag).</summary>
    public async Task CaptureAllPagesAsync(string directory)
    {
        Directory.CreateDirectory(directory);
        int n = 0;
        foreach (var entry in _entries.ToList())
        {
            if (entry.Page == null) continue;
            ShowPage(entry.Page.GetType());
            await Task.Delay(400);
            using var window = new Bitmap(Width, Height);
            DrawToBitmap(window, new Rectangle(Point.Empty, Size));
            // keep only the client area: DrawToBitmap paints the title bar in the classic style
            var origin = PointToScreen(Point.Empty);
            var client = new Rectangle(origin.X - Left, origin.Y - Top, ClientSize.Width, ClientSize.Height);
            using var bitmap = window.Clone(client, window.PixelFormat);
            bitmap.Save(Path.Combine(directory, $"{++n:00}-{entry.Page.GetType().Name}.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
    }

    private void OnManagerChanged()
    {
        UpdateHeader();
        if (Visible) _current?.RefreshPage();
        _nav.Invalidate();
    }

    public void ShowError(string message)
    {
        _error = message;
        _errorTimer.Stop();
        _errorTimer.Start();
        UpdateHeader();
    }

    private void UpdateHeader()
    {
        var m = _app.Manager;
        _deviceLabel.Text = string.IsNullOrEmpty(m.DeviceName) ? L.T("No device selected") : m.DeviceName;
        var state = m.State;
        string status = m.Status switch
        {
            ConnectionStatus.NoDevice => L.T("Choose your headphones on the Overview page"),
            ConnectionStatus.Connecting => L.T("Connecting…"),
            ConnectionStatus.Disconnected => L.T("Disconnected"),
            _ => L.T("Connected") + (state?.ModelId != null ? $" · {state.ModelId}" : "") +
                 (state?.FirmwareLeft != null ? $" · {L.T("firmware")} {state.FirmwareLeft}" : ""),
        };
        if (m.Status == ConnectionStatus.Disconnected && m.LastError != null) status += " · " + m.LastError;
        if (_error != null) status = "⚠ " + _error;
        _statusLabel.Text = status;
        _statusLabel.ForeColor = _error != null ? Theme.Bad : Theme.SubtleText;

        var items = new List<(string, int, bool)>();
        if (m.Status == ConnectionStatus.Connected && state != null)
        {
            if (state.Left != null) items.Add((L.T("L"), state.Left.Percent, state.Left.Charging == true));
            if (state.Right != null) items.Add((L.T("R"), state.Right.Percent, state.Right.Charging == true));
            if (state.Case != null) items.Add((L.T("Case"), state.Case.Percent, state.Case.Charging == true));
        }
        _battery.SetItems(items);

        _connectButton.Visible = m.Status != ConnectionStatus.NoDevice;
        _connectButton.Enabled = m.Status != ConnectionStatus.Connecting;
        _connectButton.Text = m.Status == ConnectionStatus.Connected ? L.T("Disconnect") : L.T("Connect");
    }

    private async Task OnConnectClickAsync()
    {
        try
        {
            if (_app.Manager.IsConnected) await _app.Manager.DisconnectAsync(disconnectAudio: true);
            else await _app.Manager.ConnectAsync(userInitiated: true);
        }
        catch (Exception e)
        {
            ShowError(e.Message);
        }
    }

    // ------------------------------------------------------------------ painting

    private void PaintLogo(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int s = LogicalToDeviceUnits(30);
        var badge = new RectangleF(LogicalToDeviceUnits(8), LogicalToDeviceUnits(12), s, s);
        using (var brush = new SolidBrush(Theme.Accent))
        using (var path = Theme.RoundedRect(badge, s * 0.25f))
            g.FillPath(brush, path);
        IconFactory.DrawHeadphones(g, RectangleF.Inflate(badge, -s * 0.18f, -s * 0.18f), Color.White);
        using var font = new Font("Segoe UI Semibold", 12f);
        using var text = new SolidBrush(Theme.Text);
        g.DrawString("OpenSoundcore", font, text, badge.Right + LogicalToDeviceUnits(10), badge.Y + (s - font.GetHeight(g)) / 2);
    }

    private void DrawNavItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        var entry = _entries[e.Index];
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using (var bg = new SolidBrush(Theme.Sidebar)) g.FillRectangle(bg, e.Bounds);

        if (entry.Page == null)
        {
            using var font = new Font(Font.FontFamily, Font.Size * 0.9f, FontStyle.Bold);
            using var brush = new SolidBrush(Theme.SubtleText);
            var rect = new Rectangle(e.Bounds.X + LogicalToDeviceUnits(10), e.Bounds.Y + LogicalToDeviceUnits(12), e.Bounds.Width, e.Bounds.Height);
            g.DrawString(entry.Title.ToUpperInvariant(), font, brush, rect);
            return;
        }

        bool selected = (e.State & DrawItemState.Selected) != 0;
        bool disabled = entry.Page.NeedsConnection && !_app.Manager.IsConnected;
        var itemRect = new RectangleF(e.Bounds.X + 2, e.Bounds.Y + 2, e.Bounds.Width - 4, e.Bounds.Height - 4);
        if (selected)
        {
            using var brush = new SolidBrush(Theme.AccentSoft);
            using var path = Theme.RoundedRect(itemRect, LogicalToDeviceUnits(6));
            g.FillPath(brush, path);
            using var bar = new SolidBrush(Theme.Accent);
            g.FillRectangle(bar, itemRect.X, itemRect.Y + itemRect.Height * 0.25f, LogicalToDeviceUnits(3), itemRect.Height * 0.5f);
        }
        using var textBrush = new SolidBrush(disabled ? Theme.SubtleText : Theme.Text);
        var format = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
        g.DrawString(entry.Title, Font, textBrush,
            new RectangleF(itemRect.X + LogicalToDeviceUnits(14), itemRect.Y, itemRect.Width - LogicalToDeviceUnits(16), itemRect.Height), format);
    }

    // ------------------------------------------------------------------ window behaviour

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing && Config.Current.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
        if (e.CloseReason == CloseReason.UserClosing) _app.Exit();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible)
        {
            UpdateHeader();
            _current?.RefreshPage();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _app.Manager.Changed -= OnManagerChanged;
            _errorTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
