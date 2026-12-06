# VPin-Performance-AI
Intelligent performance analysis and automatic graphics optimization for Virtual Pinball cabinets.

## Current development status

- Offline WPF desktop/cabinet prototype, German and English, four configurable keyboard-encoder buttons.
- Read-only hardware detection and VPX folder scan.
- Import real PresentMon console CSV data in either UI. Select a process/swapchain, target Hz and present/display interval metric. Reports average FPS, 1% low, P50/P95/P99, and frames above 1.5 times the refresh budget; counts missing/invalid intervals.
- Live capture, automatic optimizer, joystick input, full multi-screen integration, and local benchmark history are not yet implemented.

### CSV import
Capture a session using the free PresentMon console tool (see https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md). The supported schema requires Application, ProcessID, SwapChainAddress and MsBetweenPresents; MsBetweenDisplayChange is optional. The program separates streams and does not assume which swapchain is the playfield. For cabinet-only import, copy the CSV into `%LOCALAPPDATA%\VPinPerformanceAI\captures` beforehand. Desktop mode also provides a file picker. Choose the target refresh rate. Present intervals measure API submissions, not necessarily displayed frames. The slow-frame threshold is a heuristic, not a diagnosis. No game files are modified.

### Build and cost guard
The private repository's Windows workflow now runs manually only, with a 10-minute job timeout and three-day artifact retention. Before dispatching, verify the remaining included GitHub Actions minutes/storage and billing settings. No automatic workflow run is required by normal commits. Build locally with .NET 10 SDK on Windows:
```powershell
dotnet run --project tests/VPinPerformanceAI.Tests -c Release
dotnet publish src/VPinPerformanceAI.App -c Release -r win-x64 --self-contained true -o artifacts/portable
```
No community database, paid API, telemetry or cloud backend. See [roadmap](docs/ROADMAP.md) and [PinUP Popper guide](docs/POPPER.md).
