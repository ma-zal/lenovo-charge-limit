# Lenovo Charge Limit

Read [README.md](README.md) for user-facing behavior, build commands and known limitations. Update it when behavior changes.

## Project conventions

- The source code is public. Keep secrets, personal data and machine-specific paths out of the repository.
- Use simple technical English for code, comments, UI text, documentation and commit messages.
- Follow [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/). For example, `fix: restore the charge limit after sleep`.
- Favor simple code, low idle memory use and few dependencies. If a workaround adds too much complexity for little benefit, explain the user impact under [Known limitations](README.md#known-limitations).

## Architecture

- Use one WinForms message loop, a tray icon, a hidden top-level window for power events and one 30-second timer. Keep the window alive for the lifetime of the app.
- Keep the local mutex to allow only one instance per Windows session.
- Keep [ChargeController](src/ChargeController.cs) independent of Windows APIs. Use simulated devices in automated tests.
- Store `limit` and `exitSleepLimit` independently. Ignore unsupported values without rounding. If no valid normal limit is saved, adopt the first known Conservation Mode setting as described in [Usage](README.md#usage). Leave the hardware unchanged while the limit is unknown, including on exit.

## Hardware interface

[LenovoEnergyDrv](src/LenovoEnergyDrv.cs) opens `\\.\EnergyDrv` with shared read and write access. Use `DeviceIoControl` with code `0x831020F8` and four-byte unsigned input and output buffers.

| Command | Action |
| --- | --- |
| `0xFF` | Read the state. Reverse the byte order before checking bit 29 for Conservation Mode or bit 26 for Rapid Charge. |
| `0x8` then `0x3` | Disable Rapid Charge, then enable Conservation Mode. |
| `0x5` | Disable Conservation Mode. |

Read the current mode before writing. Skip redundant writes. After a successful change, update `BatteryChargeMode` in the existing `HKCU\Software\Lenovo\VantageService\AddinData\IdeaNotebookAddin` key. Use `Storage` for Conservation Mode and `Normal` for normal charging. A registry error does not undo a successful device change.

## Charging and power events

- For intermediate limits, skip invalid readings, including 255. Enable Conservation Mode at or above the target. Disable it strictly below the target minus three percentage points. Preserve the actual mode in between.
- On the first valid reading after startup, a target change or a return from protection, allow charging anywhere below the target. An invalid reading must not consume this first check.
- Track display off, suspend and session end separately. Apply the exit limit synchronously on suspend or session end for all presets. These events take priority over display off. Explicit Exit uses the same limit.
- Handle both resume events and canceled shutdown. Reevaluate the remaining flags after each change. If only the display is off, use Conservation Mode for intermediate presets and keep fixed presets. If the exit limit changes during a blocked shutdown, apply it immediately.
- Retry a failed fixed preset on the existing timer while awake with the display on. Stop driver retries after success. A failed status check alone must not start retries.
- Refresh the [tray icon](README.md#tray-icon) on power and theme changes and on the same timer. Use Windows power data for the charging symbol. An icon refresh alone must never call the Lenovo driver.

## Automated checks

After code changes, run the [development checks](README.md#development-checks). The test runner returns a nonzero exit code on failure. Cover threshold boundaries, overlapping events, failed reads and writes, retry, shutdown and saved settings. Keep hardware tests separate.

Use the [publish command](README.md#build-and-test) for standalone builds. Keep the output at `artifacts\win-x64\LenovoChargeLimit.exe` because Windows startup uses the full path.

## Manual checks

Record the original charging mode, Rapid Charge state, limits and startup setting before testing. Restore them afterwards.

1. Launch the app and check for one tray icon and no console. Start it again to verify the single-instance warning.
2. Open the menu with each mouse button. Choose 80% and set **On exit/sleep** to 100%. Restart the app and check both selections.
3. Compare the mode with Lenovo Vantage. Test display off, sleep and resume. Repeat with **On exit/sleep** set to 60%. Check that canceling shutdown restores the normal limit.
4. Toggle **Start with Windows** and verify the startup entry. Choose **Exit** and check that the process stops and the selected exit limit remains active.
5. For a memory check, leave the app idle for one minute with the menu closed. Check the private working set in Task Manager. The design target is below 30 MB.
6. Check the tray icon in both taskbar themes. Disconnect and reconnect power. A battery charging below the Conservation Mode threshold should show a bolt until charging stops.
