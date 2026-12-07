# VPin-Performance-AI
Intelligent performance analysis and automatic graphics optimization for Virtual Pinball cabinets.

## Current development status

- Offline WPF desktop/cabinet prototype, German and English, four configurable keyboard-encoder buttons.
- Read-only hardware detection and VPX folder scan.
- Import real PresentMon console CSV data in either UI. Select a process/swapchain, target Hz and present/display interval metric. Reports average FPS, 1% low, P50/P95/P99, and frames above 1.5 times the refresh budget; counts missing/invalid intervals.
- v0.3.0 preview: live frame-interval chart, best-effort automatic table attribution, WinMM joystick mapping, local SQLite benchmark history, rule-based advisor, guided A/B graphics tests and local profile ranking, optional Backglass/LCD-DMD output. Cabinet compatibility and measurement overhead still require real-hardware tests.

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
The optional `--process-name custom.exe` argument may be repeated for nonstandard VPX executable names. `--stop-capture` requests cancellation of our own unique ETW session. One background capture at a time. The live dashboard displays buffered PresentMon intervals when the data are fresh; table attribution is best effort using VPX process command lines and remains unknown when ambiguous. PresentMon permissions and real cabinet behavior require testing; errors are logged locally to capture-status.txt. A bounded recording is not automatically a complete gameplay benchmark.

### CSV import
Capture a session using the free PresentMon console tool (see https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md). The supported schema requires Application, ProcessID, SwapChainAddress and MsBetweenPresents; MsBetweenDisplayChange is optional. The program separates streams and does not assume which swapchain is the playfield. For cabinet-only import, copy the CSV into `%LOCALAPPDATA%\VPinPerformanceAI\captures` beforehand. Desktop mode also provides a file picker. Choose the target refresh rate. Present intervals measure API submissions, not necessarily displayed frames. The slow-frame threshold is a heuristic, not a diagnosis. No game files are modified.

### New cabinet and optimization functions

- **Live performance:** Reopen the application while recording, select the live menu and a process/swapchain. Charts represent recent PresentMon intervals; delayed CSV flushing can prevent real-time updates. The UI does not claim that a stream is the playfield.
- **Benchmark history:** Completed background captures store frame statistics per stream locally in `%LOCALAPPDATA%\VPinPerformanceAI\benchmarks.sqlite`. Absolute VPX paths are detected where the command line and process identity are unambiguous. Unknown tables remain unknown.
- **Joystick:** Map four digital buttons (left/right flipper, start, exit). Uses WinMM-compatible controllers; keyboard mapping remains supported. DirectInput/XInput-specific and physical-cabinet compatibility are not yet verified.
- **Backglass/LCD DMD:** Assign separate monitors. Optional displays show status and FPS/percentile summaries while the cabinet menu is active. Windows close when the menu loses activation; no physical DMD support or gameplay overlay.
- **AI Advisor:** Deterministic recommendations based on actual recorded frame statistics. No language model, external inference, or causal CPU/GPU diagnosis.
- **Auto Optimizer preview:** Choose a table, generate a VPX 10.8 table-specific ambient occlusion candidate, review and explicitly apply it when VPX is closed. Only the allowed graphics key is edited; original INI bytes and checksums are preserved. Rollback refuses to overwrite externally changed settings. Confirm that your actual VPX build supports the setting; no global or registry writes. Other VPX versions and the full parameter search are not yet supported.
- **Local learning:** Run baseline and candidate tests twice each, with matching scene, duration, target Hz, VPX version, driver and hardware. The application ranks comparable measurements by slow-frame proportion and P99. This is local evidence-based ranking, not a trained neural model. No automatic selection or application. Multiple streams or missing table attribution are excluded from ranking.
- The current A/B workflow returns to PinUP Popper for manual table launch. Fully autonomous repeated table launching, version detection and rollback after every possible crash are not yet implemented.

Official references: https://github.com/vpinball/vpinball/blob/master/docs/FileLayout.md and https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md .

### Neon interface (v0.3.0-preview.2)

- A shared WPF theme with blue/turquoise accents, selected-item focus borders, custom button templates, and a vector pinball/gauge wordmark.
- A dashboard with real detected CPU, GPU, RAM, playfield resolution, configured target refresh rate and PresentMon status. Latest stored measurement is dated and identified; unknown values are never simulated. On narrow screens the dashboard sidebar collapses to preserve cabinet navigation.
- Animated frame-delivery score (minimum 120 valid intervals): 60% target FPS attainment (capped at 1), 25% target frame budget / P99 (capped at 1), 15% fraction of intervals not exceeding the slow-frame threshold. It is not a general hardware score, measured visual quality or an input-latency score. No data means no score.
- Live frame chart and gauge display buffered PresentMon data; saved measurements are labeled separately.
- A/B comparison bars show median FPS, median P99 and median slow-frame proportion from repeated comparable recordings, with signed percentage changes when the baseline is nonzero. No chart until both profiles have enough evidence. The user still decides whether to retain a candidate.
- Brief page-transition animations respect Windows animation/high-contrast settings. Backglass and LCD DMD use the same palette and logo and display FPS, P99 and slow-frame share. Auxiliary windows are only visible while the cabinet interface is active; there is no overlay during normal gameplay.
- Actual Windows visuals, monitor rotation/DPI, and overhead on a physical cabinet still require testing. No new external dependency or online service for the visual redesign.

### Build and cost guard
Public repository Windows CI runs on main code changes using standard Windows runners, with concurrency cancellation, a 10-minute job timeout and three-day artifact retention. No paid runner, service or API. Manual builds are also supported. Build locally with .NET 10 SDK on Windows:
```powershell
dotnet run --project tests/VPinPerformanceAI.Tests -c Release
dotnet publish src/VPinPerformanceAI.App -c Release -r win-x64 --self-contained true -o artifacts/portable
```
No community database, paid API, telemetry or cloud backend. See [roadmap](docs/ROADMAP.md) and [PinUP Popper guide](docs/POPPER.md).
