namespace mazal.LenovoChargeLimit;

internal enum TrayState { Outline, Charging, Paused, Full, Error }

/// <summary>Fields of the Windows SYSTEM_POWER_STATUS structure used for the tray icon.</summary>
internal readonly record struct PowerStatus(byte AcLineStatus, byte BatteryFlag, byte BatteryPercent);

/// <summary>Maps the Windows power status and the last known device state to the tray icon. Contains no Windows calls.</summary>
internal static class TrayStatus
{
    private const byte AcOffline = 0;
    private const byte AcOnline = 1;
    private const byte FlagCharging = 8;
    private const byte FlagNoBattery = 128;
    private const byte Unknown = 255;

    public static TrayState Resolve(PowerStatus? power, bool deviceError, bool? conservationMode)
    {
        if (deviceError)
            return TrayState.Error;
        if (power is not PowerStatus p || p.AcLineStatus != AcOnline
            || p.BatteryFlag == Unknown || (p.BatteryFlag & FlagNoBattery) != 0)
            return TrayState.Outline;
        if ((p.BatteryFlag & FlagCharging) != 0)
            return TrayState.Charging;
        if (conservationMode == true)
            return TrayState.Paused;
        return p.BatteryPercent == 100 ? TrayState.Full : TrayState.Outline;
    }

    public static string HoverText(string appName, PowerStatus? power, TrayState state, int? target)
    {
        string percent = power is { BatteryPercent: <= 100 } p ? $"{p.BatteryPercent} %" : "unknown";
        return $"{appName}\nBattery: {percent}, {Describe(power, state)}\n{LimitText(target)}";
    }

    public static string LimitText(int? target) => target is int t ? $"Limit: {t} %" : "Limit: unknown";

    private static string Describe(PowerStatus? power, TrayState state) => state switch
    {
        TrayState.Error => "device error",
        TrayState.Charging => "charging",
        TrayState.Paused => "charging paused",
        TrayState.Full => "fully charged",
        _ => power switch
        {
            null or { BatteryFlag: Unknown } => "power status unknown",
            { BatteryFlag: var flag } when (flag & FlagNoBattery) != 0 => "no battery",
            { AcLineStatus: AcOffline } => "on battery",
            { AcLineStatus: AcOnline } => "not charging",
            _ => "power status unknown",
        },
    };
}
