namespace mazal.LenovoChargeLimit;

/// <summary>Conservation Mode hardware access. Both methods throw on failure.</summary>
internal interface IConservationDevice
{
    bool ReadConservationMode();
    void SetConservationMode(bool enabled);
}

/// <summary>Raw battery percentage from Windows (255 = unknown), or null when the query failed.</summary>
internal interface IBatterySensor
{
    int? ReadPercent();
}

[Flags]
internal enum Protection
{
    None = 0,
    DisplayOff = 1,
    Suspend = 2,
    SessionEnding = 4,
}

/// <summary>
/// Decides the Conservation Mode state. Contains no Windows calls, so it is testable with fakes.
/// 60 % = always on, 100 % = always off, 70–90 % = regulation with hysteresis.
/// Exit, suspend and session ending apply the exit/sleep limit (60 % or 100 %) for every target.
/// </summary>
internal sealed class ChargeController
{
    public const int MinLimit = 60;
    public const int MaxLimit = 100;
    public const int Hysteresis = 3;
    public const int DefaultExitSleepLimit = MinLimit;
    public static readonly int[] Presets = [60, 70, 80, 90, 100];

    private const Protection ExitSleepFlags = Protection.Suspend | Protection.SessionEnding;

    private readonly IConservationDevice _device;
    private readonly IBatterySensor _battery;
    private Protection _protection;
    private bool _fresh = true;
    private string? _writeError;
    private string? _readError;

    public ChargeController(IConservationDevice device, IBatterySensor battery)
    {
        _device = device;
        _battery = battery;
    }

    public static bool IsPreset(int limit) => Array.IndexOf(Presets, limit) >= 0;

    public static bool IsExitSleepLimit(int limit) => limit is MinLimit or MaxLimit;

    /// <summary>Chosen limit, null until the user picks one or the current mode is adopted.</summary>
    public int? Target { get; private set; }

    /// <summary>Limit applied on Exit, suspend and session ending: 60 % or 100 %.</summary>
    public int ExitSleepLimit { get; private set; } = DefaultExitSleepLimit;

    /// <summary>Last known actual device state, null when unknown.</summary>
    public bool? ConservationMode { get; private set; }

    /// <summary>Battery percentage from the latest reading, null when that reading was invalid.</summary>
    public int? BatteryPercent { get; private set; }

    public string? LastError => _writeError ?? _readError;

    public bool IsRegulating => Target is > MinLimit and < MaxLimit;

    public bool IsProtecting => IsRegulating && _protection != Protection.None;

    /// <summary>Awake with display on: no display-off, suspend or session-ending flag is active.</summary>
    public bool IsAwake => _protection == Protection.None;

    /// <summary>
    /// Awake with display on: regulate 70–90 %, or retry a failed apply for 60 % and 100 %.
    /// A status read failure alone (RefreshStatus) does not start polling.
    /// </summary>
    public bool NeedsPolling => IsAwake
        && (IsRegulating || (Target is MinLimit or MaxLimit && _writeError is not null));

    public void SetTarget(int limit)
    {
        if (!IsPreset(limit))
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Only preset limits are supported.");
        Target = limit;
        _fresh = true;
        Evaluate();
    }

    /// <summary>
    /// Without a target, adopts the last read mode as a target: on = 60 %, off = 100 %.
    /// Never writes, because the mode already matches. Returns true only when a target was adopted now.
    /// </summary>
    public bool TryAdoptCurrentLimit()
    {
        if (Target is not null || ConservationMode is not bool mode)
            return false;
        Target = mode ? MinLimit : MaxLimit;
        return true;
    }

    /// <summary>Stores the exit/sleep limit. It is applied now only while suspend or session ending is active.</summary>
    public void SetExitSleepLimit(int limit)
    {
        if (!IsExitSleepLimit(limit))
            throw new ArgumentOutOfRangeException(nameof(limit), limit, "Only 60 or 100 is supported.");
        ExitSleepLimit = limit;
        if ((_protection & ExitSleepFlags) != 0)
            Evaluate();
    }

    /// <summary>Called on limit change, start, power events and every polling interval.</summary>
    public void Evaluate()
    {
        if (Target is not int target)
            return;

        if ((_protection & ExitSleepFlags) != 0)
        {
            Apply(ExitSleepLimit == MinLimit);
            return;
        }

        if (target == MinLimit)
        {
            Apply(true);
            return;
        }

        if (target == MaxLimit)
        {
            Apply(false);
            return;
        }

        if (_protection != Protection.None)
        {
            Apply(true); // display off only
            return;
        }

        if (ReadBattery() is not int percent)
            return; // invalid sample, keep _fresh for the next valid one

        if (percent >= target)
        {
            if (Apply(true))
                _fresh = false;
        }
        else if (_fresh || percent < target - Hysteresis)
        {
            if (Apply(false))
                _fresh = false;
        }
        else if (ReadMode())
        {
            // inside the band: keep the actual mode, so an old write failure no longer matters
            _writeError = null;
        }
    }

    /// <summary>
    /// Display off / suspend / session ending. Suspend and session ending apply the exit/sleep limit.
    /// Display off alone turns Conservation Mode on for 70–90 % and keeps 60 % and 100 % unchanged.
    /// </summary>
    public void SetProtection(Protection flag, bool active)
    {
        Protection old = _protection;
        _protection = active ? old | flag : old & ~flag;
        if (_protection == old)
            return;

        if (_protection == Protection.None)
            _fresh = true; // return: first valid reading may allow charging anywhere below target
        Evaluate();
    }

    /// <summary>Reads battery and actual mode for display. Never writes.</summary>
    public void RefreshStatus()
    {
        ReadBattery();
        ReadMode();
    }

    /// <summary>A write error stays until an evaluation succeeds.</summary>
    public void Retry()
    {
        RefreshStatus();
        Evaluate();
    }

    /// <summary>Explicit Exit: apply the exit/sleep limit when a limit was chosen. Returns false on failure.</summary>
    public bool Shutdown() => Target is null || Apply(ExitSleepLimit == MinLimit);

    private int? ReadBattery()
    {
        int? percent = _battery.ReadPercent();
        BatteryPercent = percent is >= 0 and <= 100 ? percent : null;
        return BatteryPercent;
    }

    private bool ReadMode()
    {
        try
        {
            ConservationMode = _device.ReadConservationMode();
            _readError = null;
            return true;
        }
        catch (Exception ex)
        {
            ConservationMode = null;
            _readError = ex.Message;
            return false;
        }
    }

    private bool Apply(bool enabled)
    {
        bool? known = null;
        try
        {
            known = _device.ReadConservationMode();
            if (known != enabled)
            {
                _device.SetConservationMode(enabled);
                known = enabled;
            }
            ConservationMode = known;
            _writeError = null;
            _readError = null;
            return true;
        }
        catch (Exception ex)
        {
            ConservationMode = known;
            _writeError = ex.Message;
            return false;
        }
    }
}
