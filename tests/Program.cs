using mazal.LenovoChargeLimit;

var tests = new (string Name, Action Body)[]
{
    ("target 80: on at 80, kept at 77, off at 76, band keeps off at 79", () =>
    {
        var (c, d, b) = Make(mode: false, percent: 80);
        c.SetTarget(80);
        Check(d.Mode, "on at 80");
        b.Percent = 77; c.Evaluate();
        Check(d.Mode, "kept on at 77");
        b.Percent = 76; c.Evaluate();
        Check(!d.Mode, "off at 76");
        b.Percent = 79; c.Evaluate();
        Check(!d.Mode, "still off at 79 inside band");
        Equal(2, d.Writes, "writes");
    }),
    ("target 80: return at 79 turns off (display)", () =>
    {
        var (c, d, b) = Make(mode: false, percent: 85);
        c.SetTarget(80);
        b.Percent = 79; c.Evaluate();
        Check(d.Mode, "band keeps on");
        c.SetProtection(Protection.DisplayOff, true);
        Check(d.Mode && !c.NeedsPolling, "protected, polling paused");
        c.SetProtection(Protection.DisplayOff, false);
        Check(!d.Mode && c.NeedsPolling, "off after return at 79");
    }),
    ("target 80: return at 79 turns off (resume)", () =>
    {
        var (c, d, b) = Make(mode: false, percent: 85);
        c.SetTarget(80);
        b.Percent = 79;
        c.SetProtection(Protection.Suspend, true);
        c.SetProtection(Protection.Suspend, false);
        c.SetProtection(Protection.Suspend, false); // second resume kind is a no-op
        Check(!d.Mode, "off after resume at 79");
    }),
    ("first reading after start allows charging inside band", () =>
    {
        var (c, d, _) = Make(mode: true, percent: 78);
        c.SetTarget(80);
        Check(!d.Mode, "off at 78 on first reading");
    }),
    ("unknown 255 before first reading is skipped", () =>
    {
        var (c, d, b) = Make(mode: true, percent: 255);
        c.SetTarget(80);
        Check(d.Mode && d.Writes == 0, "no change on 255");
        Check(c.BatteryPercent is null, "no percentage stored");
        b.Percent = null; c.Evaluate();
        Check(d.Mode && d.Writes == 0, "no change on failed query");
        b.Percent = 78; c.Evaluate();
        Check(!d.Mode, "first valid reading still allows charging");
    }),
    ("invalid reading after a valid one shows unknown and keeps mode", () =>
    {
        var (c, d, b) = Make(mode: false, percent: 85);
        c.SetTarget(80);
        Equal(85, c.BatteryPercent, "valid reading shown");
        b.Percent = null; c.Evaluate();
        Check(c.BatteryPercent is null && d.Mode, "null: unknown, mode kept");
        b.Percent = 79; c.RefreshStatus();
        Equal(79, c.BatteryPercent, "valid again");
        b.Percent = 255; c.RefreshStatus();
        Check(c.BatteryPercent is null && d.Mode && d.Writes == 1, "255: unknown, mode kept");
    }),
    ("boundaries", () =>
    {
        var (c, d, _) = Make(mode: false, percent: 30);
        c.SetTarget(60);
        Check(d.Mode && !c.NeedsPolling, "60 = on, no polling");
        c.SetTarget(100);
        Check(!d.Mode && !c.NeedsPolling, "100 = off, no polling");

        (c, d, var b) = Make(mode: false, percent: 70);
        c.SetTarget(70);
        Check(d.Mode, "70 on at 70");
        b.Percent = 67; c.Evaluate();
        Check(d.Mode, "70 kept at 67");
        b.Percent = 66; c.Evaluate();
        Check(!d.Mode, "70 off at 66");

        (c, d, b) = Make(mode: false, percent: 100);
        c.SetTarget(90);
        Check(d.Mode, "90 on at 100");
        b.Percent = 87; c.Evaluate();
        Check(d.Mode, "90 kept at 87");
        b.Percent = 86; c.Evaluate();
        Check(!d.Mode, "90 off at 86");
        b.Percent = 101; c.Evaluate();
        Check(c.BatteryPercent is null && !d.Mode, "101 shown as unknown, mode kept");
        b.Percent = 0; c.Evaluate();
        Check(!d.Mode, "0 stays off");
    }),
    ("only presets are accepted", () =>
    {
        var (c, d, _) = Make(mode: false, percent: 50);
        foreach (int bad in new[] { 59, 61, 75, 99, 101 })
            Throws(() => c.SetTarget(bad), $"{bad} rejected");
        Check(c.Target is null && d.Writes == 0, "rejected limits change nothing");
        foreach (int bad in new[] { 59, 70, 80, 101 })
            Throws(() => c.SetExitSleepLimit(bad), $"exit/sleep {bad} rejected");
        Equal(60, c.ExitSleepLimit, "exit/sleep default");
    }),
    ("display off only: 70-90 on, 60 and 100 unchanged", () =>
    {
        foreach (int target in ChargeController.Presets)
        {
            var (c, d, _) = Make(mode: false, percent: 50);
            c.SetTarget(target);
            c.SetExitSleepLimit(target == 60 ? 100 : 60); // must not be used for display off
            int writes = d.Writes;
            bool before = d.Mode;
            c.SetProtection(Protection.DisplayOff, true);
            if (c.IsRegulating)
                Check(d.Mode, $"{target}: on at display off");
            else
                Check(d.Mode == before && d.Writes == writes, $"{target}: unchanged at display off");
            c.SetProtection(Protection.DisplayOff, false);
            Check(d.Mode == before, $"{target}: restored at display on");
        }
    }),
    ("suspend and session ending apply exit/sleep limit for all presets, then restore", () =>
    {
        foreach (var flag in new[] { Protection.Suspend, Protection.SessionEnding })
        foreach (int exitSleep in new[] { 60, 100 })
        foreach (int target in ChargeController.Presets)
        {
            var (c, d, _) = Make(mode: false, percent: 50);
            c.SetExitSleepLimit(exitSleep);
            c.SetTarget(target);
            bool normal = d.Mode;
            c.SetProtection(flag, true);
            Check(d.Mode == (exitSleep == 60) && !c.NeedsPolling, $"{flag} {target}/{exitSleep}: exit/sleep mode");
            Equal(target, c.Target, "target kept");
            c.SetProtection(flag, false);
            Check(d.Mode == normal, $"{flag} {target}/{exitSleep}: normal target restored");
        }
    }),
    ("suspend after display off, resume to display off", () =>
    {
        var (c, d, _) = Make(mode: false, percent: 50);
        c.SetTarget(80);
        c.SetExitSleepLimit(100);
        c.SetProtection(Protection.DisplayOff, true);
        Check(d.Mode, "display off: on");
        c.SetProtection(Protection.Suspend, true);
        Check(!d.Mode, "suspend: 100 applied");
        c.SetProtection(Protection.Suspend, false);
        Check(d.Mode && c.IsProtecting, "resume to display off: on again");
        c.SetProtection(Protection.DisplayOff, false);
        Check(!d.Mode && c.NeedsPolling, "display on: regulation");

        (c, d, _) = Make(mode: false, percent: 50);
        c.SetTarget(100);
        c.SetProtection(Protection.DisplayOff, true);
        c.SetProtection(Protection.Suspend, true);
        Check(d.Mode, "100 target, suspend: 60 applied");
        c.SetProtection(Protection.Suspend, false);
        Check(!d.Mode, "resume to display off: 100 restored");
    }),
    ("exit/sleep selection does not override active target", () =>
    {
        var (c, d, _) = Make(mode: false, percent: 85);
        c.SetTarget(80);
        c.SetExitSleepLimit(100);
        Check(d.Mode && d.Writes == 1, "normal operation unchanged");
        c.SetProtection(Protection.DisplayOff, true);
        c.SetExitSleepLimit(60);
        c.SetExitSleepLimit(100);
        Check(d.Mode && d.Writes == 1, "display off unchanged");
        c.SetProtection(Protection.SessionEnding, true);
        Check(!d.Mode, "session ending: 100");
        c.SetExitSleepLimit(60);
        Check(d.Mode, "change during session ending applies");
    }),
    ("no target: hardware never changes", () =>
    {
        foreach (bool mode in new[] { false, true })
        {
            var (c, d, _) = Make(mode, percent: 50);
            c.SetExitSleepLimit(mode ? 100 : 60);
            c.SetProtection(Protection.DisplayOff, true);
            c.SetProtection(Protection.Suspend, true);
            c.SetProtection(Protection.SessionEnding, true);
            c.SetExitSleepLimit(mode ? 100 : 60);
            c.SetProtection(Protection.Suspend, false);
            c.SetProtection(Protection.SessionEnding, false);
            c.SetProtection(Protection.DisplayOff, false);
            c.Evaluate(); c.Retry();
            Check(c.Shutdown() && d.Mode == mode && d.Writes == 0, $"mode {mode} untouched");
        }
    }),
    ("sleep and display off overlap", () =>
    {
        var (c, d, _) = Make(mode: false, percent: 50);
        c.SetTarget(80);
        c.SetProtection(Protection.DisplayOff, true);
        Check(d.Mode && d.Writes == 1, "on at display off");
        c.SetProtection(Protection.Suspend, true);
        c.SetProtection(Protection.Suspend, false);
        Check(d.Mode && c.IsProtecting, "display still off after resume");
        c.Evaluate();
        Check(d.Mode, "evaluation keeps protection");
        c.SetProtection(Protection.DisplayOff, false);
        Check(!d.Mode && d.Writes == 2, "off when last flag cleared");

        c.SetProtection(Protection.Suspend, true);
        c.SetProtection(Protection.DisplayOff, true);
        c.SetProtection(Protection.DisplayOff, false);
        Check(d.Mode, "suspend still active");
        c.SetProtection(Protection.Suspend, false);
        Check(!d.Mode, "off after resume");

        c.SetProtection(Protection.SessionEnding, true);
        Check(d.Mode, "on at session ending");
        c.SetProtection(Protection.SessionEnding, false);
        Check(!d.Mode, "off after cancelled session end");
    }),
    ("device failure is reported and retry works", () =>
    {
        var (c, d, _) = Make(mode: false, percent: 85);
        d.Fail = true;
        c.SetTarget(80);
        Check(c.LastError is not null && !d.Mode, "error reported, nothing pretended");
        Check(c.ConservationMode is null, "mode unknown");
        d.Fail = false;
        c.Retry();
        Check(c.LastError is null && d.Mode && c.ConservationMode == true, "retry applied");

        (c, d, _) = Make(mode: false, percent: 50);
        c.SetTarget(80);
        d.Fail = true;
        c.SetProtection(Protection.DisplayOff, true);
        Check(c.LastError is not null && !d.Mode, "protection failure reported");
        d.Fail = false;
        c.Retry();
        Check(d.Mode, "retry during protection enables");
    }),
    ("write-only failure at 80, retry at 80 enables", () =>
    {
        var (c, d, _) = Make(mode: false, percent: 80);
        d.FailWrite = true;
        c.SetTarget(80);
        Check(c.LastError is not null && c.ConservationMode == false, "write error, actual mode known");
        c.Retry();
        Check(c.LastError is not null && !d.Mode, "retry still failing keeps the error");
        d.FailWrite = false;
        c.Retry();
        Check(c.LastError is null && d.Mode && c.ConservationMode == true, "retry applied");
        Equal(1, d.Writes, "writes");
    }),
    ("write failure at 80, then 79 in band keeps actual mode and clears error", () =>
    {
        var (c, d, b) = Make(mode: false, percent: 76);
        c.SetTarget(80);
        b.Percent = 80; d.FailWrite = true; c.Evaluate();
        Check(c.LastError is not null && !d.Mode, "enable failed at 80");
        b.Percent = 79; c.Retry();
        Check(c.LastError is null && !d.Mode && c.ConservationMode == false, "retry at 79 keeps off, no error");

        (c, d, b) = Make(mode: false, percent: 76);
        c.SetTarget(80);
        b.Percent = 80; d.FailWrite = true; c.Evaluate();
        b.Percent = 79; c.Evaluate();
        Check(c.LastError is null && !d.Mode, "timer evaluation at 79 clears the stale error");
        Equal(0, d.Writes, "writes");
    }),
    ("fixed target: failed apply after resume is retried by polling until success", () =>
    {
        foreach (var (target, sleep) in new[] { (60, 100), (100, 60) })
        foreach (bool readFailure in new[] { true, false })
        {
            string name = $"{target}/{sleep} {(readFailure ? "read" : "write")} failure";
            bool normal = target == 60;
            var (c, d, _) = Make(mode: false, percent: 50);
            c.SetExitSleepLimit(sleep);
            c.SetTarget(target);
            Check(d.Mode == normal && !c.NeedsPolling, $"{name}: applied, no polling");
            c.SetProtection(Protection.Suspend, true);
            Check(d.Mode != normal, $"{name}: sleep limit applied");
            if (readFailure) d.Fail = true; else d.FailWrite = true;
            c.SetProtection(Protection.Suspend, false);
            Check(d.Mode != normal && c.LastError is not null && c.NeedsPolling, $"{name}: resume failed, polling");
            c.Evaluate();
            Check(d.Mode != normal && c.NeedsPolling, $"{name}: still failing, keeps polling");
            d.Fail = d.FailWrite = false;
            c.Evaluate();
            Check(d.Mode == normal && c.LastError is null && !c.NeedsPolling, $"{name}: recovered, polling stops");
        }
    }),
    ("retry polling never starts without target, on status read failure or during protection", () =>
    {
        var (c, d, _) = Make(mode: false, percent: 50);
        d.Fail = true;
        c.RefreshStatus(); c.Retry();
        Check(c.LastError is not null && !c.NeedsPolling, "no target");

        (c, d, _) = Make(mode: false, percent: 50);
        c.SetTarget(60);
        d.Fail = true;
        c.RefreshStatus();
        Check(c.LastError is not null && !c.NeedsPolling, "status read failure only");

        (c, d, _) = Make(mode: false, percent: 50);
        c.SetTarget(60);
        c.SetExitSleepLimit(100);
        d.Fail = true;
        c.SetProtection(Protection.Suspend, true);
        Check(c.LastError is not null && !c.NeedsPolling, "failure during suspend");

        (c, d, _) = Make(mode: false, percent: 50);
        c.SetTarget(100);
        d.Fail = true;
        c.SetProtection(Protection.DisplayOff, true);
        c.Retry();
        Check(c.LastError is not null && !c.NeedsPolling, "failure during display off");
        c.SetProtection(Protection.DisplayOff, false);
        Check(c.LastError is not null && c.NeedsPolling, "display on: failed apply polls");
    }),
    ("exit applies exit/sleep limit for all presets", () =>
    {
        foreach (int exitSleep in new[] { 60, 100 })
        foreach (int target in ChargeController.Presets)
        {
            var (c, d, _) = Make(mode: false, percent: 50);
            c.SetTarget(target);
            c.SetExitSleepLimit(exitSleep);
            Check(c.Shutdown() && d.Mode == (exitSleep == 60), $"{target}/{exitSleep}: exit mode");
        }

        var (c2, d2, _) = Make(mode: true, percent: 50);
        c2.SetExitSleepLimit(100);
        Check(c2.Shutdown() && d2.Mode && d2.Writes == 0, "no limit: nothing changed");

        (c2, d2, _) = Make(mode: false, percent: 85);
        c2.SetTarget(80);
        d2.Fail = true;
        Check(!c2.Shutdown() && c2.LastError is not null, "failure reported");
    }),
    ("no redundant writes", () =>
    {
        var (c, d, _) = Make(mode: false, percent: 90);
        c.SetTarget(80);
        c.Evaluate(); c.Evaluate(); c.RefreshStatus();
        Equal(1, d.Writes, "writes");
    }),
    ("settings parsing", () =>
    {
        var def = Settings.Default;
        Equal(new Settings(null, 60), def, "defaults");
        foreach (var s in new[] { new Settings(80, 100), new Settings(null, 100), new Settings(60, 60) })
            Equal(s, SettingsStore.Parse(SettingsStore.Serialize(s)), "round trip");
        Equal(new Settings(80, 60), SettingsStore.Parse("{ \"limit\": 80 }"), "default exit/sleep");
        Equal(def, SettingsStore.Parse("{ \"limit\": 75 }"), "unsupported preset ignored");
        Equal(def, SettingsStore.Parse("{ \"limit\": 59 }"), "below range");
        Equal(def, SettingsStore.Parse("{ \"limit\": 101 }"), "above range");
        Equal(def, SettingsStore.Parse("{ \"limit\": \"80\" }"), "string");
        Equal(def, SettingsStore.Parse("{ \"limit\": 80.5 }"), "fraction");
        Equal(new Settings(null, 100), SettingsStore.Parse("{ \"limit\": 75, \"exitSleepLimit\": 100 }"), "independent: bad limit");
        Equal(new Settings(90, 60), SettingsStore.Parse("{ \"limit\": 90, \"exitSleepLimit\": 80 }"), "independent: bad exit/sleep");
        Equal(def, SettingsStore.Parse("[80]"), "array");
        Equal(def, SettingsStore.Parse("{ broken"), "invalid json");
        Equal(def, SettingsStore.Parse(""), "empty");
    }),
    ("tray state priorities", () =>
    {
        var charging = new PowerStatus(1, 8, 80);
        Equal(TrayState.Error, TrayStatus.Resolve(charging, deviceError: true, true), "device error first");
        Equal(TrayState.Error, TrayStatus.Resolve(null, deviceError: true, null), "error without power status");
        Equal(TrayState.Outline, TrayStatus.Resolve(null, false, true), "query failed");
        Equal(TrayState.Outline, TrayStatus.Resolve(new PowerStatus(0, 8, 80), false, true), "on battery");
        Equal(TrayState.Outline, TrayStatus.Resolve(new PowerStatus(255, 8, 80), false, true), "AC unknown");
        Equal(TrayState.Outline, TrayStatus.Resolve(new PowerStatus(1, 255, 100), false, true), "flag unknown 255");
        Equal(TrayState.Outline, TrayStatus.Resolve(new PowerStatus(1, 128 | 8, 100), false, true), "no battery bit");
        Equal(TrayState.Charging, TrayStatus.Resolve(charging, false, true), "charging even with conservation");
        Equal(TrayState.Charging, TrayStatus.Resolve(new PowerStatus(1, 8 | 1, 100), false, null), "charging at 100");
        Equal(TrayState.Charging, TrayStatus.Resolve(new PowerStatus(1, 8 | 1, 100), false, true), "charging before pause at 100");
        Equal(TrayState.Paused, TrayStatus.Resolve(new PowerStatus(1, 1, 100), false, true), "pause before full at 100");
        Equal(TrayState.Full, TrayStatus.Resolve(new PowerStatus(1, 1, 100), false, false), "full with conservation off");
        Equal(TrayState.Paused, TrayStatus.Resolve(new PowerStatus(1, 1, 60), false, true), "paused");
        Equal(TrayState.Paused, TrayStatus.Resolve(new PowerStatus(1, 0, 255), false, true), "unknown percent is not full");
        Equal(TrayState.Outline, TrayStatus.Resolve(new PowerStatus(1, 1, 60), false, false), "conservation off");
        Equal(TrayState.Outline, TrayStatus.Resolve(new PowerStatus(1, 1, 60), false, null), "conservation unknown");
    }),
    ("tray hover text shows percent, state and limit", () =>
    {
        var power = new PowerStatus(1, 8, 72);
        Equal("App\nBattery: 72 %, charging\nLimit: 80 %",
            TrayStatus.HoverText("App", power, TrayState.Charging, 80), "charging");
        Equal("App\nBattery: 60 %, charging paused\nLimit: 60 %",
            TrayStatus.HoverText("App", new PowerStatus(1, 1, 60), TrayState.Paused, 60), "paused");
        Equal("App\nBattery: 100 %, fully charged\nLimit: 100 %",
            TrayStatus.HoverText("App", new PowerStatus(1, 1, 100), TrayState.Full, 100), "full");
        Equal("App\nBattery: 72 %, device error\nLimit: 80 %",
            TrayStatus.HoverText("App", power, TrayState.Error, 80), "error");
        Equal("App\nBattery: 50 %, on battery\nLimit: unknown",
            TrayStatus.HoverText("App", new PowerStatus(0, 0, 50), TrayState.Outline, null), "on battery, no target");
        Equal("App\nBattery: 50 %, not charging\nLimit: 80 %",
            TrayStatus.HoverText("App", new PowerStatus(1, 0, 50), TrayState.Outline, 80), "not charging");
        Equal("App\nBattery: unknown, no battery\nLimit: 80 %",
            TrayStatus.HoverText("App", new PowerStatus(1, 128, 255), TrayState.Outline, 80), "no battery");
        Equal("App\nBattery: unknown, power status unknown\nLimit: 80 %",
            TrayStatus.HoverText("App", null, TrayState.Outline, 80), "query failed");
        Equal("App\nBattery: 50 %, power status unknown\nLimit: 80 %",
            TrayStatus.HoverText("App", new PowerStatus(1, 255, 50), TrayState.Outline, 80), "flag 255");
        Equal("App\nBattery: 50 %, power status unknown\nLimit: 80 %",
            TrayStatus.HoverText("App", new PowerStatus(255, 0, 50), TrayState.Outline, 80), "AC 255");
    }),
    ("limit text: target or unknown", () =>
    {
        foreach (int target in ChargeController.Presets)
            Equal($"Limit: {target} %", TrayStatus.LimitText(target), $"{target}");
        Equal("Limit: unknown", TrayStatus.LimitText(null), "no target");
    }),
    ("first start adopts the current mode without writes", () =>
    {
        foreach (bool mode in new[] { true, false })
        {
            var (c, d, _) = Make(mode, percent: 50);
            c.SetExitSleepLimit(100);
            Check(!c.TryAdoptCurrentLimit() && c.Target is null, $"{mode}: nothing adopted before a status read");
            c.RefreshStatus();
            Check(c.TryAdoptCurrentLimit(), $"{mode}: adopted");
            Equal(mode ? 60 : 100, c.Target, $"{mode}: target");
            Equal(100, c.ExitSleepLimit, $"{mode}: exit/sleep kept");
            Check(!c.TryAdoptCurrentLimit(), $"{mode}: adopted only once");
            Check(d.Mode == mode && d.Writes == 0, $"{mode}: no writes");
        }
    }),
    ("adoption waits for a successful read and retry", () =>
    {
        var (c, d, _) = Make(mode: true, percent: 50);
        d.Fail = true;
        c.RefreshStatus();
        Check(!c.TryAdoptCurrentLimit() && c.Target is null && c.LastError is not null, "no guess on read failure");
        c.Retry();
        Check(!c.TryAdoptCurrentLimit() && c.Target is null, "failed retry adopts nothing");
        d.Fail = false;
        c.Retry();
        Check(c.TryAdoptCurrentLimit() && c.Target == 60 && c.LastError is null, "retry adopts");
        Equal(0, d.Writes, "writes");
    }),
    ("adoption never replaces a saved choice", () =>
    {
        var (c, d, _) = Make(mode: true, percent: 50);
        c.SetTarget(80);
        c.RefreshStatus();
        Check(!c.TryAdoptCurrentLimit() && c.Target == 80, "saved 80 kept");

        (c, d, _) = Make(mode: false, percent: 50);
        c.SetTarget(60);
        d.Mode = false; // changed by another tool
        c.RefreshStatus();
        Check(!c.TryAdoptCurrentLimit() && c.Target == 60, "saved 60 kept");
    }),
    ("awake flag drives the icon timer for every target", () =>
    {
        foreach (int? target in new int?[] { null, 60, 80, 100 })
        {
            var (c, _, _) = Make(mode: false, percent: 50);
            if (target is int t) c.SetTarget(t);
            Check(c.IsAwake, $"{target}: awake at start");
            Check(c.NeedsPolling == (target == 80), $"{target}: evaluation only when regulating");
            c.SetProtection(Protection.DisplayOff, true);
            Check(!c.IsAwake && !c.NeedsPolling, $"{target}: display off stops the timer");
            c.SetProtection(Protection.Suspend, true);
            c.SetProtection(Protection.DisplayOff, false);
            Check(!c.IsAwake, $"{target}: suspend still active");
            c.SetProtection(Protection.Suspend, false);
            Check(c.IsAwake, $"{target}: awake again");
        }
    }),
    ("settings path: uses publisher folder", () =>
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Equal(Path.Combine(local, "mazal", "LenovoChargeLimit", "settings.json"), SettingsStore.FilePath, "settings path");
    }),
};

int failed = 0;
foreach (var (name, body) in tests)
{
    try
    {
        body();
        Console.WriteLine($"PASS  {name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"FAIL  {name}: {ex.Message}");
    }
}
Console.WriteLine(failed == 0 ? $"All {tests.Length} tests passed." : $"{failed} of {tests.Length} tests failed.");
return failed == 0 ? 0 : 1;

static (ChargeController, FakeDevice, FakeBattery) Make(bool mode, int? percent)
{
    var device = new FakeDevice { Mode = mode };
    var battery = new FakeBattery { Percent = percent };
    return (new ChargeController(device, battery), device, battery);
}

static void Check(bool condition, string message)
{
    if (!condition)
        throw new Exception(message);
}

static void Equal<T>(T expected, T actual, string message)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"{message}: expected {expected}, got {actual}");
}

static void Throws(Action action, string message)
{
    try
    {
        action();
    }
    catch (ArgumentOutOfRangeException)
    {
        return;
    }
    throw new Exception(message);
}

internal sealed class FakeDevice : IConservationDevice
{
    public bool Mode;
    public bool Fail;
    public bool FailWrite;
    public int Writes;

    public bool ReadConservationMode() => Fail ? throw new InvalidOperationException("fake device failure") : Mode;

    public void SetConservationMode(bool enabled)
    {
        if (Fail || FailWrite)
            throw new InvalidOperationException("fake device failure");
        Mode = enabled;
        Writes++;
    }
}

internal sealed class FakeBattery : IBatterySensor
{
    public int? Percent;
    public int? ReadPercent() => Percent;
}
