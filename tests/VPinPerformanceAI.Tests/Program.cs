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
}
finally { Directory.Delete(root, recursive: true); }
