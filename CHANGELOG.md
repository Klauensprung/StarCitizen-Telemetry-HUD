# Changelog

All notable changes to this project are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-12-30

### Added

- Customizable Star Citizen telemetry HUD with draggable widgets, groups, and a telemetry explorer.
- Customizable third-person flight HUD template with heading bar, compass rose, location and contract details, speed/G and altitude tapes, ship-health and shield gauges, boost/fuel bars, and quantum-travel indicators; **Regenerate Flight HUD** replaces generated widgets while preserving custom ones.
- Per-widget editing in the HUD editor: dragging moves a single widget by default, Shift+drag moves the whole group; widgets can be dragged between groups or into **Ungrouped**.
- Snapping while dragging: widgets snap to a 10 px grid and to nearby widgets (edges and centers) with visual guide lines; hold Ctrl while dragging to disable snapping.
- Tabbed configurator UI with collapsible settings sections.
- Full localization of the application via .resx resources: neutral English and German (`Lang.resx`, `Lang.de.resx`), following the Windows culture.
- Voice commands with push-to-talk (default F8, optional Shift/Alt modifier), microphone selection and test, editable phrase bindings, and an optional local Voicebox backend.
- Automatic detection of installed Windows speech languages for voice recognition, plus diagnostics showing which recognizer and languages were detected so missed commands can be traced.
- Game-action hotkeys and DirectToggle actions covering ship lights, shields, and other toggleable states.
- Tray icon with hide/show, drag/click-through toggles, and Start-on-launch options; the app registers a Windows Start menu shortcut on first launch.
- Optional `Install.ps1` for a per-user install.
- Visual Studio launch profiles (`Properties/launchSettings.json`) with Demo variants that run the overlay with `--demo` sample telemetry — no Star Citizen or game connection needed; demo values change over time (animated health, shields, speed, altitude, fuel, heading, flight mode, gear, QT countdown, and more).

### Changed

- Target framework is now .NET 11 only (`net11.0-windows`).
- Telemetry integration uses the stable [ROBdk97.ScLocalTelemetry](https://www.nuget.org/packages/ROBdk97.ScLocalTelemetry) NuGet package (1.0.3).
- HUD passphrase is read automatically from the local Star Citizen profile; it is never stored in HUD settings.
- Source organized into folders (`Controls/`, `Editor/`, `Hud/`, `Localization/`, `Telemetry/`, `Voice/`, …) with shared WPF control styling.
- Removed duplicate navigation: the toolbar no longer repeats Settings, Telemetry explorer, and Hotkeys buttons that duplicate the tabs, no longer has a language toggle button (language is selected in Settings), and the Hotkeys/Settings panels no longer contain links to their own tabs.
- Render path optimized: cached frozen brushes, static typefaces, equality-guarded value updates, and bounded animations.

### Fixed

- HUD editor now supports moving individual widgets instead of only whole groups.
- Snapping while dragging no longer lags: the guide-line overlay is now a lightweight layered GDI window instead of a full-screen per-pixel WPF window.
- Fixed jumpy snapping: vertical drags now snap against vertical edges (previously they used horizontal targets from other widgets), and the grid acts as a small magnet instead of forcing every position onto 10 px steps.
- `Install.ps1` and README referenced the removed `net10.0-windows` target; both updated to the .NET 11 workflow.

[1.0.0]: https://github.com/ROBdk97/StarCitizen-Telemetry-HUD/releases/tag/v1.0.0