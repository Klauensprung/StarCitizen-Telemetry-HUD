# Star Citizen Overlay

Custom Windows HUD widgets for Star Citizen, powered by [ROBdk97.ScLocalTelemetry](https://www.nuget.org/packages/ROBdk97.ScLocalTelemetry).

![Configurator showing grouped widgets and a shield indicator](docs/screenshots/configurator.png)

## Start menu

Open the published executable once. After that, press the Windows key and search for **Star Citizen Telemetry HUD**. The app creates a shortcut for your Windows account on first launch.

`Install.ps1` is optional if you want to copy the app to a stable per-user install folder.

## Run

Use the .NET 11 SDK to build both Windows targets. The .NET 10 SDK can build the .NET 10 target with `-p:TargetFrameworks=net10.0-windows`.

```powershell
dotnet run --framework net10.0-windows -- --demo
```

For live telemetry, run without `--demo` and enable **Game Telemetry** in Star Citizen’s FOIP settings (also enable **Game Telemetry Actions** for in-game hotkeys). The HUD reads the passphrase from the local Star Citizen profile automatically; it does not need an environment variable or save the passphrase in HUD settings. Use borderless or windowed mode. [Telemetry setup guide](https://github.com/ROBdk97/star-citizen-local-telemetry/blob/main/docs/setup.md)

## Controls

| Control | Action |
| --- | --- |
| Ctrl+Alt+F9 | Toggle HUD drag and click-through modes |
| Ctrl+Alt+F10 | Hide or show the HUD |
| Drag a HUD widget | Move its group |
| Shift+drag a HUD widget | Move only that widget |
| Drop a widget on a group in the list | Move it to that group. Drop on **Ungrouped** to remove it |

Create groups with **Overlay group** and expand or collapse them with their arrows. Use **Telemetry explorer** to browse fields and preview widgets. **Edit state rules** maps states to colors, circles, and optional text. Game-action hotkeys require a build that advertises those actions.

Use **Flight HUD template** to add an editable, transparent flight layout: a degree heading bar with a compass rose, current location and tracked-contract details across the top, speed/G and altitude/radar-altitude/vertical-speed tapes, compact ship-health and shield-face gauges, boost/fuel bars, operator mode, gear, pressure, lights, and quantum-travel destination/ETA/distance. Contract details include the giver, objective, and objective progress when reported. The QT-state indicator appears only while idle; retracted or unreported landing gear and inactive operator modes are omitted. Use **Regenerate Flight HUD** to replace generated template widgets without manually deleting them; custom widgets in the group are preserved. You can add fields from **Browse telemetry**, change formats/ranges, and move the whole group or individual instruments. Flight values use the game's wire units: speed and vertical speed are m/s, altitude is metres, and heading is degrees. The compass rose indicates the ship's nose direction; the typed telemetry API does not expose XYZ velocity (or a velocity vector for drift direction), pitch/roll attitude, or target/aiming-pip data.

## Screenshots

![Telemetry explorer showing sample player health](docs/screenshots/telemetry-explorer.png)

![Green and red rules for a shield indicator](docs/screenshots/state-rules.png)

## Voice commands

Open **Hotkeys → Voice commands** or use the tray menu. Pick a **Push-to-talk key** (default **F8**), optionally with **Shift** or **Alt**, and apply the settings. Hold that key while saying a phrase such as **hide overlay**, then release it. A sound confirms whether a phrase matched. Select your microphone, use **Test microphone** to check its level and recognition, then apply the settings. Edit phrase bindings in the same menu.

Windows Speech uses an installed Windows recognizer. The optional **Voicebox** backend uses a running local server at `http://127.0.0.1:17493`. Game commands use the same action support and foreground checks as hotkeys. Audio is captured only while the shortcut is held and is kept in memory.

## Acknowledgments

Thanks to ROBdk97 for publishing and maintaining [ROBdk97.ScLocalTelemetry](https://www.nuget.org/packages/ROBdk97.ScLocalTelemetry), the library that powers the HUD's Star Citizen telemetry.
