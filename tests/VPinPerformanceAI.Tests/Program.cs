using VPinPerformanceAI.Core;

static void Require(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    Console.WriteLine("PASS: " + message);
}
var root = Path.Combine(Path.GetTempPath(), "vpin-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
try
{
    Directory.CreateDirectory(Path.Combine(root, "sub"));
    File.WriteAllText(Path.Combine(root, "a.vpx"), "");
    File.WriteAllText(Path.Combine(root, "sub", "b.VPX"), "");
    File.WriteAllText(Path.Combine(root, "ignore.txt"), "");
    Require(TableScanner.Scan(root).Length == 2, "VPX recursive, case-insensitive scan");
    using var cancellation = new CancellationTokenSource();
    cancellation.Cancel();
    try { TableScanner.Scan(root, cancellation.Token); throw new Exception("Cancellation ignored"); }
    catch (OperationCanceledException) { Console.WriteLine("PASS: scan cancellation"); }
    var store = new SettingsStore(Path.Combine(root, "settings", "settings.json"));
    Require(store.Load() == new LocalSettings(), "Default settings");
    var settings = new LocalSettings { Language = "de", TableFolder = root, Previous = "A" };
    store.Save(settings);
    Require(store.Load() == settings, "Settings round trip");
    store.Save(settings with { Language = "en" });
    Require(store.Load().Language == "en", "Settings replacement");
    Require(ButtonMap.IsUnique(new[] { "A", "B", "Return", "Escape" }), "Valid mapping");
    Require(!ButtonMap.IsUnique(new[] { "A", "a", "Return", "Escape" }), "Reject duplicates");
    var stable = FrameAnalysis.Calculate(Enumerable.Repeat(1000.0 / 60, 100), 60);
    Require(Math.Abs(stable.AverageFps - 60) < .001 && stable.SlowFrames == 0, "Stable 60 Hz");
    var mixed = FrameAnalysis.Calculate(Enumerable.Repeat(10.0, 99).Append(50.0), 100);
    Require(mixed.P99Ms == 10 && mixed.OnePercentLowFps == 20 && mixed.SlowFrames == 1, "Nearest rank and 1% low");
    try { FrameAnalysis.Calculate(new[] { double.NaN }, 60); throw new Exception("Invalid interval accepted"); }
    catch (InvalidDataException) { Console.WriteLine("PASS: reject nonfinite interval"); }
    var csv = Path.Combine(root, "capture.csv");
    File.WriteAllLines(csv, new[] {
        "Application,ProcessID,SwapChainAddress,MsBetweenPresents,MsBetweenDisplayChange",
        "\"VPinball, test.exe\",1,0xA,16.67,16.67",
        "\"VPinball, test.exe\",1,0xA,33.34,NA",
        "\"VPinball, test.exe\",1,0xB,8.33,0",
        "Other.exe,2,0xA,0,NaN"
    });
    var streams = PresentMonCsv.Read(csv);
    Require(streams.Length == 3 && streams[0].PresentIntervals.Count == 2 && streams[0].DisplayIntervals.Count == 1
        && streams[0].MissingDisplay == 1 && streams[0].Application.Contains(','), "CSV groups, quotes and missing display");
    Require(streams.Single(x => x.ProcessId == "2").InvalidPresent == 1, "Invalid present interval counted");
    var output = Path.Combine(root, "out with spaces.csv");
    var command = CaptureArguments.Build(output, "VPinPerformanceAI-test", 120, 15);
    Require(command.Contains("--v1_metrics") && command.Contains("--no_track_input")
        && command.Contains("--terminate_after_timed") && command.Contains(output)
        && command.Contains("VPinballX64.exe"), "PresentMon arguments");
    Require(!command.Contains("--restart_as_admin") && !command.Contains("--stop_existing_session"), "No elevation or shared session takeover");
    var custom = CaptureArguments.Build(output, "VPinPerformanceAI-test", 60, 0, new[] { "custom.exe", "CUSTOM.exe" });
    Require(custom.Count(x => x == "--process_name") == 1 && !custom.Contains("--delay"), "Deduplicated custom target, zero delay");
    try { CaptureArguments.Build(output, "VPinPerformanceAI-test", 301, 0); throw new Exception("Invalid duration accepted"); }
    catch (ArgumentOutOfRangeException) { Console.WriteLine("PASS: reject excessive duration"); }
    try { CaptureArguments.Build(output, "shared-session", 60, 0); throw new Exception("Shared session accepted"); }
    catch (ArgumentException) { Console.WriteLine("PASS: reject shared session name"); }
    try { CaptureArguments.Build(output, "VPinPerformanceAI-test", 60, 0, new[] { "../other.exe" }); throw new Exception("Invalid target accepted"); }
    catch (ArgumentException) { Console.WriteLine("PASS: reject path as process name"); }
}
finally { Directory.Delete(root, recursive: true); }
