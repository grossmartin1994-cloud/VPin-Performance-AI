# VPin-Performance-AI
Intelligent performance analysis and automatic graphics optimization for Virtual Pinball cabinets.

## Current development status

- Offline WPF desktop/cabinet prototype, German and English, four configurable keyboard-encoder buttons.
- Read-only hardware detection and VPX folder scan.
- Import real PresentMon console CSV data in either UI. Select a process/swapchain, target Hz and present/display interval metric. Reports average FPS, 1% low, P50/P95/P99, and frames above 1.5 times the refresh budget; counts missing/invalid intervals.
- v0.2.0-preview.1: timed background PresentMon capture, cabinet launch/cancel/status menu, and optional command-line integration. Live dashboards, automatic table attribution, optimizer, joystick input, full multi-screen integration and local benchmark history remain future work.

### Background capture (preview)

1. Download the official free **PresentMon 2.x console executable**, e.g. version 2.3.1, from https://github.com/GameTechDev/PresentMon/releases. Select it in Desktop Mode → Record VPX performance. No automatic download or elevation.
2. In Cabinet Mode, choose Record VPX performance, a capture duration and a delay for starting the table. Confirm. The UI exits; launch the table normally through Popper. Choose a delay long enough to exclude loading as far as practicable.
3. The independent worker records matching VPX process names to a local CSV for the requested duration. No global hooks or foreground windows are created by the worker. No config files are changed.
4. Open VPin Performance AI after the session. Check last recording status and select the completed CSV to analyze. Choose the correct playfield swapchain and target refresh rate. A capture may contain multiple VPX processes, or no VPX frames if a table was not running.
5. Cancel via the recording menu or the CLI. Incomplete captures are not included in the normal CSV list.

Optional explicit Popper integration (place before launching VPX in a backed-up user-managed launch script, adjust paths; do not add until tested):
```bat
start "" "C:\vPinball\VPinPerformanceAI\VPinPerformanceAI.exe" --capture-vpx --seconds 120 --delay 15
```
The optional `--process-name custom.exe` argument may be repeated for nonstandard VPX executable names. `--stop-capture` requests cancellation of our own unique ETW session. One background capture at a time. No live dashboard or verified gameplay/table attribution yet. PresentMon permissions and real cabinet behavior require testing; errors are logged locally to capture-status.txt. A bounded recording is not automatically a complete gameplay benchmark.

### CSV import
Capture a session using the free PresentMon console tool (see https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md). The supported schema requires Application, ProcessID, SwapChainAddress and MsBetweenPresents; MsBetweenDisplayChange is optional. The program separates streams and does not assume which swapchain is the playfield. For cabinet-only import, copy the CSV into `%LOCALAPPDATA%\VPinPerformanceAI\captures` beforehand. Desktop mode also provides a file picker. Choose the target refresh rate. Present intervals measure API submissions, not necessarily displayed frames. The slow-frame threshold is a heuristic, not a diagnosis. No game files are modified.

### Build and cost guard
Public repository Windows CI runs on main code changes using standard Windows runners, with concurrency cancellation, a 10-minute job timeout and three-day artifact retention. No paid runner, service or API. Manual builds are also supported. Build locally with .NET 10 SDK on Windows:
```powershell
dotnet run --project tests/VPinPerformanceAI.Tests -c Release
dotnet publish src/VPinPerformanceAI.App -c Release -r win-x64 --self-contained true -o artifacts/portable
```
No community database, paid API, telemetry or cloud backend. See [roadmap](docs/ROADMAP.md) and [PinUP Popper guide](docs/POPPER.md).
