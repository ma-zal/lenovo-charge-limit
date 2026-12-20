using System.ComponentModel;
using System.Runtime.InteropServices;

namespace mazal.LenovoChargingLimit;

internal sealed class TrayContext : ApplicationContext
{
    private readonly ChargeController _controller = new(new LenovoEnergyDrv(), new SystemBattery());
    private readonly TrayIcons _icons = new();
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu = new();
    private readonly ToolStripMenuItem _batteryItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _modeItem = new() { Enabled = false };
    private readonly ToolStripMenuItem _limitItem = new() { Enabled = false };
    private readonly List<(int Limit, ToolStripMenuItem Item)> _presetItems = [];
    private readonly ToolStripMenuItem _exitSleepItem = new("On exit/sleep");
    private readonly ToolStripMenuItem _exitSleep100Item = new("Set limit to 100%");
    private readonly ToolStripMenuItem _exitSleep60Item = new("Set limit to 60%");
    private readonly ToolStripMenuItem _retryItem = new("Retry");
    private readonly ToolStripMenuItem _startupItem = new("Start with Windows");
    private readonly ToolStripMenuItem _exitItem = new("Exit");
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30_000 };
    private readonly PowerEventWindow _power = new();
    private bool _closed;
    private bool _exiting;

    public TrayContext()
    {
        _menu.Items.AddRange(new ToolStripItem[] { _batteryItem, _modeItem, _limitItem, new ToolStripSeparator() });
        foreach (int limit in ChargeController.Presets)
        {
            var item = new ToolStripMenuItem($"{limit} %");
            item.Click += (_, _) => SelectLimit(limit);
            _presetItems.Add((limit, item));
            _menu.Items.Add(item);
        }
        _exitSleepItem.DropDownItems.AddRange(new ToolStripItem[] { _exitSleep100Item, _exitSleep60Item });
        _menu.Items.AddRange(new ToolStripItem[]
        {
            new ToolStripSeparator(), _exitSleepItem, new ToolStripSeparator(),
            _retryItem, _startupItem, new ToolStripSeparator(), _exitItem,
        });

        _exitSleep100Item.Click += (_, _) => SelectExitSleepLimit(ChargeController.MaxLimit);
        _exitSleep60Item.Click += (_, _) => SelectExitSleepLimit(ChargeController.MinLimit);
        _retryItem.Click += (_, _) => { _controller.Retry(); UpdateUi(); };
        _startupItem.Click += (_, _) => ToggleAutostart();
        _exitItem.Click += (_, _) => ExitApplication();
        _menu.Opening += OnMenuOpening;

        _icon = new NotifyIcon
        {
            Icon = _icons.Get(TrayState.Outline),
            Text = Program.AppName,
            ContextMenuStrip = _menu,
            Visible = true,
        };
        // Right click shows the standard context menu. Left click shows the same menu.
        // The hidden power window becomes foreground, so the menu closes when the user clicks elsewhere.
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left)
                return;
            SetForegroundWindow(_power.Handle);
            _menu.Show(Cursor.Position);
        };

        // The timer also refreshes the tray icon, so it runs while awake even without regulation.
        _timer.Tick += (_, _) =>
        {
            if (_controller.NeedsPolling)
                _controller.Evaluate();
            UpdateUi();
        };

        _power.PowerStatusChanged += UpdateUi;
        _power.ThemeChanged += () =>
        {
            if (_closed || _exiting)
                return; // UpdateUi would not replace the old icon
            _icons.RefreshTheme();
            UpdateUi();
        };

        _power.DisplayOffChanged += off => Protect(Protection.DisplayOff, off);
        _power.Suspending += () => Protect(Protection.Suspend, true);
        _power.Resumed += () => Protect(Protection.Suspend, false);
        _power.QueryEndSession += () => Protect(Protection.SessionEnding, true);
        _power.EndSession += ending =>
        {
            if (ending)
                EndOfSession();
            else
                Protect(Protection.SessionEnding, false);
        };

        var settings = SettingsStore.Load();
        _controller.SetExitSleepLimit(settings.ExitSleepLimit);
        string? hint = null;
        if (settings.Limit is int saved)
        {
            _controller.SetTarget(saved);
        }
        else
        {
            _controller.RefreshStatus();
            hint = "Click the tray icon to choose a charging limit.";
        }
        UpdateUi();

        // Shown once per start. It includes the first-start hint, because a new balloon replaces the old one.
        if (!_power.Register())
        {
            string warning = "Some power notifications could not be registered. "
                + "Some sleep or display changes may be missed, so the On exit/sleep limit or display-off protection may not apply.";
            _icon.ShowBalloonTip(10_000, Program.AppName, hint is null ? warning : $"{warning}\n{hint}", ToolTipIcon.Warning);
        }
        else if (hint is not null)
        {
            _icon.ShowBalloonTip(5000, Program.AppName, hint, ToolTipIcon.Info);
        }
    }

    private void OnMenuOpening(object? sender, CancelEventArgs e)
    {
        _controller.RefreshStatus();
        _startupItem.Checked = IsAutostartEnabled();
        UpdateUi();
        e.Cancel = false;
    }

    private void Protect(Protection flag, bool active)
    {
        _controller.SetProtection(flag, active);
        UpdateUi();
    }

    private void SelectLimit(int limit)
    {
        _controller.SetTarget(limit);
        SaveSettings();
        UpdateUi();
    }

    private void SelectExitSleepLimit(int limit)
    {
        _controller.SetExitSleepLimit(limit);
        SaveSettings();
        UpdateUi();
    }

    private void SaveSettings()
    {
        try
        {
            SettingsStore.Save(new Settings(_controller.Target, _controller.ExitSleepLimit));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"The setting could not be saved and applies only until exit.\n\n{ex.Message}",
                Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ToggleAutostart()
    {
        try
        {
            Autostart.SetEnabled(!Autostart.IsEnabled());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            MessageBox.Show($"Start with Windows could not be changed.\n\n{ex.Message}",
                Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        _startupItem.Checked = IsAutostartEnabled();
    }

    private static bool IsAutostartEnabled()
    {
        try
        {
            return Autostart.IsEnabled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private void UpdateUi()
    {
        if (_closed || _exiting)
            return;

        var c = _controller;
        var power = SystemBattery.ReadStatus();
        _batteryItem.Text = power is { BatteryPercent: <= 100 } p ? $"Battery: {p.BatteryPercent} %" : "Battery: unknown";
        _modeItem.Text = c.LastError is string error
            ? $"Error: {Shorten(error, 80)}"
            : c.ConservationMode switch
            {
                true => "Conservation Mode: On",
                false => "Conservation Mode: Off",
                null => "Conservation Mode: unknown",
            };
        string limitText = c.Target is int t ? $"Limit: {t} %" : "Limit: not set";
        _limitItem.Text = limitText;

        foreach (var (limit, item) in _presetItems)
            item.Checked = c.Target == limit;
        _exitSleep100Item.Checked = c.ExitSleepLimit == ChargeController.MaxLimit;
        _exitSleep60Item.Checked = c.ExitSleepLimit == ChargeController.MinLimit;
        _retryItem.Visible = c.LastError is not null;

        var state = TrayStatus.Resolve(power, c.LastError is not null, c.ConservationMode);
        var icon = _icons.Get(state);
        if (!ReferenceEquals(_icon.Icon, icon))
            _icon.Icon = icon;
        _icon.Text = Shorten(TrayStatus.HoverText(Program.AppName, power, state, c.Target), 127);

        // Change Enabled only on a real change, so UI updates never restart the interval.
        if (_timer.Enabled != c.IsAwake)
            _timer.Enabled = c.IsAwake;
    }

    private static string Shorten(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private void ExitApplication()
    {
        _exiting = true; // events during the message box must not restart the timer
        _timer.Stop();
        if (!_controller.Shutdown())
        {
            string failure = _controller.ExitSleepLimit == ChargeController.MinLimit
                ? "Conservation Mode could not be turned on, the battery may charge to 100%."
                : "Conservation Mode could not be turned off, charging may stay limited.";
            MessageBox.Show($"{failure}\n\n{_controller.LastError}",
                Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        ExitThread();
    }

    /// <summary>Logoff or shutdown: keep the On exit/sleep limit, do not restore the normal limit.</summary>
    private void EndOfSession()
    {
        _exiting = true;
        _timer.Stop();
        _controller.SetProtection(Protection.SessionEnding, true); // no-op after WM_QUERYENDSESSION
        ExitThread();
    }

    protected override void ExitThreadCore()
    {
        if (!_closed)
        {
            _closed = true;
            _timer.Dispose();
            _power.Dispose();
            _icon.Visible = false;
            _icon.Dispose();
            _icons.Dispose();
            _menu.Dispose();
        }
        base.ExitThreadCore();
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
