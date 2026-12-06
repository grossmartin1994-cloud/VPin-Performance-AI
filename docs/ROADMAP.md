# VPin Performance AI – development roadmap

Offline-first Windows companion; no accounts, community database, telemetry, cloud or external AI API. Do not touch ROMs, NVRAM, scores, table scripts, physics, DOF outputs or security settings. All settings writes require version-aware validation, backup, confirmation and recovery.

## v0.1 foundation
- .NET 10 WPF desktop and fullscreen cabinet views sharing core logic.
- Keyboard-encoder navigation: previous/next, confirm, back; configurable mapping and clear focus. USB joystick/HID mapping and all dialogs without a keyboard are further acceptance milestones, not claims of compatibility.
- Read-only Windows hardware/display discovery and user-scoped VPX table folder scan; optional Popper detection.
- German/English UI, local settings, portable x64 build, tests.
- Popper launch via separate emulator/shortcut with --cabinet; no modifications to existing scripts. Cabinet screen/rotation, multi-display and return-to-Popper require physical testing.

## v0.2 monitor
Document and pin PresentMon version and license; record frame events per process/swapchain, distinguish displayed/presented frames, report missing data honestly. Low-overhead sensor collection. No focus interception during gameplay.
## v0.3 benchmark
Baseline and repeatable measurements, warm-up, P95/P99, 1% low, stutter rate, CSV/JSON; local SQLite. Distinguish idle rendering from gameplay and avoid claiming comparable results when workloads differ.
## v0.4 advisor
Explain measured facts versus suspected bottlenecks. Transparent rules and uncertainty. No external model.
## v0.5 optimizer
Allowlisted per-version VPX settings, per-table profiles where supported, safe atomic updates, durable backups and rollback journal. Bounded A/B search, cancellation, compare and confirm. Quality, balanced, performance, competitive and custom profiles. Actual input-to-photon latency requires external measurement.
## v0.6 adaptive optimization
Learn locally from prior comparable runs; no shared table database. Account for VPX version, backend, hardware, refresh rate, resolution and variability.
## v0.7 cabinet integration
Foreground-only controller navigation, keyboard encoder and HID/DirectInput/XInput as verified, mapping wizard, Playfield/Backglass/LCD DMD, local single-instance IPC, Popper launch/close and passive session monitoring. No overlays or focus changes during play by default.
## Release
Windows CI, portable builds, bilingual documentation, physical cabinet acceptance tests (including return to Popper, mixed DPI/rotation, controller conflicts), third-party license review.

References: https://learn.microsoft.com/en-us/dotnet/core/project-sdk/msbuild-props-desktop ; https://www.nailbuster.com/wikipinup/doku.php?id=emulators ; https://github.com/GameTechDev/PresentMon
