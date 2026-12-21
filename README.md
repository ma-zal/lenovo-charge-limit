# Lenovo Charge Limit

Some Lenovo IdeaPad and Yoga laptops can only charge to about **60%** in Conservation Mode or **100%** in normal mode. There is no built-in option in between.

Lenovo Charge Limit adds **70%, 80% and 90%** by automatically switching between those two modes. Choose your limit from the Windows system tray.

![Lenovo Charge Limit tray menu in light mode with a 60% limit selected and Conservation Mode on](docs/screenshot-light.png)

If you prefer the command line, try our sister project [Lenovo Charge Limit CLI](https://github.com/ma-zal/lenovo-charge-limit-cli).

## Requirements

- Windows x64.
- A Lenovo laptop that supports Conservation Mode through the Lenovo ACPI-Compliant Virtual Power Controller driver.

The app runs under your user account without administrator rights, a service or a scheduled task.

## Installation

1. If you're switching from Lenovo Charge Limit CLI, run `max-charge 100` once to remove its scheduled watcher. The two apps can override each other.
2. Place the standalone `LenovoChargeLimit.exe` in a folder where you want to keep it. If you [build from source](#build-and-test), run it directly from `artifacts\win-x64`.
3. Run the executable. Look under hidden icons in the system tray if needed.

## Usage

Left-click or right-click the tray icon to open the menu. If no limit is saved, the app uses the current Conservation Mode setting to select and save **60%** when on or **100%** when off. You can change this limit at any time.

| Menu item | What it does |
| --- | --- |
| **60%, 70%, 80%, 90% or 100%** | Sets the normal limit while the app runs. |
| **On exit/sleep** | Sets a separate limit of 60% (default) or 100% for exit, sleep, sign-out and shutdown. |
| **Start with Windows** | Starts the app when you sign in. Off by default. |
| **Exit** | Applies the exit limit and stops the app. |

The app restores your normal limit when it starts or the laptop wakes up. It saves both limits in `%LocalAppData%\mazal\LenovoChargeLimit\settings.json`.

**Limit** and the check mark show your normal limit. For example, an 80% limit still reads 80% when the app turns on Conservation Mode.

If you see a device error, check the Lenovo driver and choose **Retry**. If the app cannot apply your normal limit, it retries every 30 seconds while the computer is awake and the display is on.

### Tray icon

Hover over the battery icon to see the battery level, status and selected limit. The icon follows the Windows taskbar theme.

| Symbol | Meaning |
| --- | --- |
| Lightning bolt | Windows reports that the battery is charging, even if Conservation Mode is on. |
| Green pause | The laptop is plugged in, Conservation Mode is on and charging has stopped, even at 100%. |
| Check mark | The laptop is plugged in at 100%, charging has stopped and Conservation Mode is off. |
| Empty outline | The laptop is unplugged, idle or its power status is unavailable. |
| Exclamation mark | The app could not read or change the charging mode. |

## How it works

The laptop provides two charging modes. Conservation Mode limits charging to about 60%. Normal mode allows charging to 100%. For the three intermediate limits, the app checks the battery every 30 seconds and switches between these modes.

For example, with an **80% limit**, the app turns on Conservation Mode at 80% or higher. Charging can resume below 77%. This gap prevents frequent switching. After startup, a limit change or a return from sleep, charging can resume at any level below 80%.

When only the display turns off, the app pauses monitoring and uses Conservation Mode for the intermediate limits. Dimming has no effect. If the laptop goes to sleep, **On exit/sleep** takes priority. Monitoring resumes when the laptop is awake and the display is on.

## Known limitations

- **Battery readings.** The app cannot discharge the battery to a lower target. Rounded or missing readings and the 30-second interval can let charging go slightly above the target.
- **Rapid Charge.** Conservation Mode turns off Rapid Charge. To restore it, select 100% and enable Rapid Charge in Lenovo Vantage.
- **Unexpected stops.** A crash, forced shutdown or power loss can leave the last hardware mode active. Restart the app and check the mode, or change it in Vantage.
- **Modern Standby.** Some laptops may turn off the display without reporting sleep to the app. In that case, only the display-off rule applies.
- **Other charging tools.** Other apps and signed-in users can change the hardware mode. Once the app applies a 60% or 100% preset, it stops polling the Lenovo driver. Open the menu to refresh the mode.
- **Automatic startup.** The check mark appears only when the startup entry points to the exact executable you are running. If you move the app, enable **Start with Windows** from the new location to update the entry. Windows can block startup even when the menu item is checked.

## Build and test

Use the .NET 10 SDK on Windows. From the project root, run this command to build the standalone app with the .NET runtime included.

```powershell
dotnet publish src -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:DebugType=None -o ./artifacts/win-x64
```

Run **`artifacts\win-x64\LenovoChargeLimit.exe`**. For updates, choose **Exit** in the tray, repeat the same command and start the same executable. This keeps **Start with Windows** pointing to the updated app.

For a smaller executable, use `--self-contained false`. That build requires the .NET 10 Desktop Runtime.

### Development checks

These commands compile the app under `src\bin` and run the tests. To update the standalone executable, use the publish command above.

```powershell
dotnet build src -c Release
dotnet run --project tests -c Release
```

The tests use a simulated battery and device. They leave charging settings unchanged. See [Manual checks](AGENTS.md#manual-checks) for hardware testing.

## Uninstallation

Turn off **Start with Windows**, choose your preferred exit limit, select **Exit** and delete the executable. To remove saved settings, delete `%LocalAppData%\mazal\LenovoChargeLimit\settings.json`.
