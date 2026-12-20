using System.Runtime.InteropServices;

namespace mazal.LenovoChargingLimit;

/// <summary>Hidden top-level window receiving power, display and session-end messages.</summary>
internal sealed class PowerEventWindow : NativeWindow, IDisposable
{
    private const int WM_QUERYENDSESSION = 0x0011;
    private const int WM_ENDSESSION = 0x0016;
    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_POWERBROADCAST = 0x0218;
    private const int WM_THEMECHANGED = 0x031A;
    private const int PBT_APMSUSPEND = 0x0004;
    private const int PBT_APMPOWERSTATUSCHANGE = 0x000A;
    private const int PBT_APMRESUMESUSPEND = 0x0007;
    private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    private const int PBT_POWERSETTINGCHANGE = 0x8013;
    private const int DEVICE_NOTIFY_WINDOW_HANDLE = 0;

    private static readonly Guid ConsoleDisplayState = new("6FE69556-704A-47A0-8F24-C28D936FDA47");

    private IntPtr _displayNotification;
    private IntPtr _suspendNotification;

    public event Action<bool>? DisplayOffChanged;
    public event Action? Suspending;
    public event Action? Resumed;
    public event Action? QueryEndSession;
    public event Action<bool>? EndSession;
    public event Action? PowerStatusChanged;
    public event Action? ThemeChanged;

    public PowerEventWindow() => CreateHandle(new CreateParams { Caption = "LenovoChargingLimit power events" });

    /// <summary>
    /// Call after subscribing; Windows sends the current display state right away.
    /// Returns false when Windows rejected a registration.
    /// </summary>
    public bool Register()
    {
        var guid = ConsoleDisplayState;
        _displayNotification = RegisterPowerSettingNotification(Handle, ref guid, DEVICE_NOTIFY_WINDOW_HANDLE);
        _suspendNotification = RegisterSuspendResumeNotification(Handle, DEVICE_NOTIFY_WINDOW_HANDLE);
        return _displayNotification != IntPtr.Zero && _suspendNotification != IntPtr.Zero;
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WM_POWERBROADCAST:
                switch ((int)m.WParam)
                {
                    case PBT_APMSUSPEND:
                        Suspending?.Invoke();
                        break;
                    case PBT_APMRESUMEAUTOMATIC:
                    case PBT_APMRESUMESUSPEND:
                        Resumed?.Invoke();
                        break;
                    case PBT_POWERSETTINGCHANGE:
                        HandleSetting(m.LParam);
                        break;
                    case PBT_APMPOWERSTATUSCHANGE:
                        PowerStatusChanged?.Invoke();
                        break;
                }
                m.Result = 1;
                return;

            case WM_SETTINGCHANGE:
            case WM_THEMECHANGED:
                ThemeChanged?.Invoke();
                break;

            case WM_QUERYENDSESSION:
                QueryEndSession?.Invoke();
                m.Result = 1;
                return;

            case WM_ENDSESSION:
                EndSession?.Invoke(m.WParam != IntPtr.Zero);
                m.Result = 0;
                return;
        }
        base.WndProc(ref m);
    }

    private void HandleSetting(IntPtr setting)
    {
        // POWERBROADCAST_SETTING { GUID PowerSetting; DWORD DataLength; UCHAR Data[] }
        var guid = Marshal.PtrToStructure<Guid>(setting);
        int length = Marshal.ReadInt32(setting, 16);
        if (guid != ConsoleDisplayState || length < sizeof(int))
            return;
        int state = Marshal.ReadInt32(setting, 20); // 0 = off, 1 = on, 2 = dimmed
        DisplayOffChanged?.Invoke(state == 0);
    }

    public void Dispose()
    {
        if (_displayNotification != IntPtr.Zero)
        {
            UnregisterPowerSettingNotification(_displayNotification);
            _displayNotification = IntPtr.Zero;
        }
        if (_suspendNotification != IntPtr.Zero)
        {
            UnregisterSuspendResumeNotification(_suspendNotification);
            _suspendNotification = IntPtr.Zero;
        }
        if (Handle != IntPtr.Zero)
            DestroyHandle();
    }

    [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr RegisterPowerSettingNotification(IntPtr hRecipient, ref Guid powerSettingGuid, int flags);

    [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterPowerSettingNotification(IntPtr handle);

    [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr RegisterSuspendResumeNotification(IntPtr hRecipient, int flags);

    [DllImport("user32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterSuspendResumeNotification(IntPtr handle);
}
