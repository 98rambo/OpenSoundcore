using OpenSoundcore.Protocol;
using OpenSoundcore.Services;

namespace OpenSoundcore.UI;

/// <summary>Shared services handed to the UI.</summary>
public sealed class AppServices
{
    public required DeviceManager Manager { get; init; }
    public required AppActions Actions { get; init; }
    public required HotkeyService Hotkeys { get; init; }
    public required HttpRemote Http { get; init; }
    public required Action<string, string> Notify { get; init; }
    public required Action Exit { get; init; }
}

/// <summary>Base class for settings pages: a single scrolling column of labelled rows.</summary>
public abstract class PageBase : UserControl
{
    protected readonly AppServices App;
    protected readonly TableLayoutPanel Grid;
    private readonly List<Label> _wrapLabels = new();
    protected bool Updating;

    public abstract string Title { get; }
    /// <summary>Device pages are disabled while no device is connected.</summary>
    public virtual bool NeedsConnection => false;

    protected DeviceManager Manager => App.Manager;
    protected DeviceState? State => App.Manager.State;

    protected PageBase(AppServices app)
    {
        App = app;
        AutoScroll = true;
        Padding = new Padding(LogicalToDeviceUnits(28), LogicalToDeviceUnits(18), LogicalToDeviceUnits(28), LogicalToDeviceUnits(28));
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        // The grid is laid out manually (see LayoutGrid): a docked auto-size child leaves a stale
        // scroll range behind when it shrinks, which shows a useless scrollbar.
        Grid = new TableLayoutPanel
        {
            ColumnCount = 2,
            Location = new Point(Padding.Left, Padding.Top),
            BackColor = Theme.Window,
        };
        Grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        Controls.Add(Grid);
        Grid.Layout += (_, _) =>
        {
            if (!_layingOut && IsHandleCreated) BeginInvoke(new Action(() => PerformLayout()));
        };
    }

    private bool _layingOut;

    protected override void OnLayout(LayoutEventArgs e)
    {
        LayoutGrid();
        base.OnLayout(e);
    }

    private void LayoutGrid()
    {
        int width = ClientSize.Width - Padding.Horizontal;
        if (_layingOut || width <= 0 || Grid is null) return; // layout can run from the base constructor
        _layingOut = true;
        try
        {
            UpdateWrap(width);
            int height = Grid.GetPreferredSize(new Size(width, 0)).Height;
            var scroll = AutoScrollPosition;
            Grid.SetBounds(Padding.Left + scroll.X, Padding.Top + scroll.Y, width, height);
            AutoScrollMinSize = new Size(0, height + Padding.Vertical);
        }
        finally
        {
            _layingOut = false;
        }
    }

    /// <summary>Called when the page becomes visible and whenever the device state changes.</summary>
    public virtual void RefreshPage() { }

    protected Label AddHeader(string text)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = true,
            Font = new Font(Font.FontFamily, Font.Size * 1.25f, FontStyle.Bold),
            Margin = new Padding(0, Grid.RowCount == 0 ? 0 : 18, 0, 6),
            ForeColor = Theme.Text,
        };
        AddFull(label);
        return label;
    }

    protected Label AddNote(string text)
    {
        var label = new Label
        {
            Text = text,
            AutoSize = true,
            ForeColor = Theme.SubtleText,
            Margin = new Padding(0, 2, 0, 8),
        };
        _wrapLabels.Add(label);
        AddFull(label);
        return label;
    }

    protected void AddFull(Control control)
    {
        int row = Grid.RowCount++;
        Grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Grid.Controls.Add(control, 0, row);
        Grid.SetColumnSpan(control, 2);
    }

    protected T AddRow<T>(string label, T control) where T : Control
    {
        int row = Grid.RowCount++;
        Grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var l = new Label
        {
            Text = label,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 6, 16, 6),
            ForeColor = Theme.Text,
        };
        control.Margin = new Padding(0, 4, 0, 4);
        if (control.Anchor == (AnchorStyles.Top | AnchorStyles.Left)) control.Anchor = AnchorStyles.Left;
        Grid.Controls.Add(l, 0, row);
        Grid.Controls.Add(control, 1, row);
        return control;
    }

    protected CheckBox AddCheck(string text, Action<bool> onChanged)
    {
        var check = new CheckBox { Text = text, AutoSize = true, Margin = new Padding(0, 4, 0, 4), ForeColor = Theme.Text };
        check.CheckedChanged += (_, _) =>
        {
            if (!Updating) onChanged(check.Checked);
        };
        AddFull(check);
        return check;
    }

    protected FlowLayoutPanel AddButtons(params Button[] buttons)
    {
        var flow = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            Margin = new Padding(0, 6, 0, 6),
            BackColor = Theme.Window,
        };
        foreach (var b in buttons)
        {
            b.AutoSize = true;
            b.Margin = new Padding(0, 0, 8, 0);
            flow.Controls.Add(b);
        }
        AddFull(flow);
        return flow;
    }

    protected static Button MakeButton(string text, Action onClick)
    {
        var button = new Button { Text = text, AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
        button.Click += (_, _) => onClick();
        return button;
    }

    protected ComboBox MakeCombo(int width = 260) =>
        new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(width) };

    /// <summary>Converts a size in 96-DPI pixels to device pixels (the UI is not auto-scaled).</summary>
    protected int S(int logical) => LogicalToDeviceUnits(logical);

    private void UpdateWrap(int width)
    {
        var max = new Size(Math.Max(200, width - 8), 0);
        foreach (var label in _wrapLabels)
            if (label.MaximumSize != max) label.MaximumSize = max;
    }

    /// <summary>Runs a device command and reports failures in the window header.</summary>
    protected void RunDevice(Func<SoundcoreSession, Task> action) => RunManager(() => Manager.RunAsync(action));

    /// <summary>Runs a device manager operation, shows its error in the window header and refreshes the page.</summary>
    protected async void RunManager(Func<Task<bool>> action)
    {
        bool ok = await action();
        if (!ok && FindForm() is MainForm form) form.ShowError(Manager.LastError ?? L.T("Command failed"));
        RefreshPage();
    }

    protected static void SelectByTag<T>(ComboBox combo, T value)
    {
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is ComboItem<T> item && EqualityComparer<T>.Default.Equals(item.Value, value))
            {
                combo.SelectedIndex = i;
                return;
            }
        }
        combo.SelectedIndex = -1;
    }

    protected static T? SelectedTag<T>(ComboBox combo) =>
        combo.SelectedItem is ComboItem<T> item ? item.Value : default;
}

public sealed record ComboItem<T>(string Text, T Value)
{
    public override string ToString() => Text;
}
