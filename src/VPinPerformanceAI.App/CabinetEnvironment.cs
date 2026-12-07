using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using VPinPerformanceAI.Core;
using Forms = System.Windows.Forms;

namespace VPinPerformanceAI.App;

internal static class CabinetEnvironment
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public ushort SpecVersion, DriverVersion, Size, DriverExtra;
        public uint Fields;
        public int PositionX, PositionY;
        public uint DisplayOrientation, DisplayFixedOutput;
        public short Color, Duplex, YResolution, TTOption, Collate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string FormName;
        public ushort LogPixels;
        public uint BitsPerPel, PelsWidth, PelsHeight, DisplayFlags, DisplayFrequency,
            ICMMethod, ICMIntent, MediaType, DitherType, Reserved1, Reserved2, PanningWidth, PanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string deviceName, int mode, ref DevMode settings);

    internal static MonitorMode? Playfield(string device)
    {
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == device) ?? Forms.Screen.PrimaryScreen;
        if (screen is null) return null;
        var dm = new DevMode { Size = (ushort)Marshal.SizeOf<DevMode>(), DeviceName = "", FormName = "" };
        double? hz = EnumDisplaySettings(screen.DeviceName, -1, ref dm) && dm.DisplayFrequency > 1 ? dm.DisplayFrequency : null;
        return new(screen.DeviceName, screen.Bounds.Width, screen.Bounds.Height, hz);
    }

    internal static bool WindowOnMonitor(int pid, string device)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            var hwnd = process.MainWindowHandle;
            return hwnd != IntPtr.Zero && Forms.Screen.FromHandle(hwnd).DeviceName == device;
        }
        catch (Exception) { return false; }
    }

    internal static CaptureEnvironment Describe(string table, int pid, MonitorMode? monitor)
    {
        string cpu = "", gpu = "", driver = "", version = "", backend = "", revision = "", config = "";
        try
        {
            using var search = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
            using var rows = search.Get();
            cpu = string.Join(";", rows.Cast<ManagementObject>().Select(r => { using (r) return r["Name"]?.ToString() ?? ""; }).OrderBy(x => x));
        }
        catch (Exception) { }
        try
        {
            using var search = new ManagementObjectSearcher("SELECT Name, DriverVersion FROM Win32_VideoController");
            using var rows = search.Get();
            var adapters = rows.Cast<ManagementObject>().Select(r => { using (r) return (Name:r["Name"]?.ToString() ?? "", Driver:r["DriverVersion"]?.ToString() ?? ""); }).OrderBy(x => x.Name).ToArray();
            gpu = string.Join(";", adapters.Select(x => x.Name)); driver = string.Join(";",adapters.Select(x => x.Driver));
        }
        catch (Exception) { }
        try
        {
            using var process = Process.GetProcessById(pid);
            var exe = process.MainModule?.FileName;
            if (exe is not null)
            {
                version = FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "";
                var name = Path.GetFileNameWithoutExtension(exe);
                backend = name.Contains("BGFX", StringComparison.OrdinalIgnoreCase) ? "BGFX executable" :
                    name.Contains("_GL", StringComparison.OrdinalIgnoreCase) ? "GL executable" : "DX executable (name heuristic)";
            }
        }
        catch (Exception) { }
        try
        {
            var f = new FileInfo(table);
            if (f.Exists)
            {
                revision = $"{f.Length}:{f.LastWriteTimeUtc.Ticks}";
                var ini = Path.ChangeExtension(table,".ini");
                var global = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"VPinballX","VPinballX.ini");
                config = string.Join(":", new[] {ini,global}.Select(x => File.Exists(x) ? SafeOptimizer.Hash(File.ReadAllBytes(x)) : "absent"));
            }
        }
        catch (Exception) { }
        return new(cpu,gpu,driver,version,backend,revision,config,monitor);
    }
}

internal static class ResourceProbe
{
    private static double? Number(ManagementBaseObject row, string key)
    {
        try { return row[key] is { } value ? Convert.ToDouble(value,CultureInfo.InvariantCulture) : null; }
        catch (Exception) { return null; }
    }
    private static void Query(string query, Action<ManagementObject> read)
    {
        try
        {
            using var search = new ManagementObjectSearcher(query);
            search.Options.Timeout = TimeSpan.FromSeconds(1);
            using var rows = search.Get();
            foreach (ManagementObject row in rows) { using (row) read(row); }
        }
        catch (Exception) { }
    }
    internal static ResourceSample Read()
    {
        double? cpu=null, peak=null, ram=null, gpu=null, video=null, vram=null, disk=null, mhz=null;
        Query("SELECT Name, PercentProcessorTime, ProcessorFrequency FROM Win32_PerfFormattedData_Counters_ProcessorInformation",r=>
        {
            var name=r["Name"]?.ToString()??"";
            var n=Number(r,"PercentProcessorTime");
            if(name=="_Total") { cpu=n; mhz=Number(r,"ProcessorFrequency"); }
            else if(!name.Contains("_Total") && n is double x) peak=Math.Max(peak??0,x);
        });
        Query("SELECT PercentCommittedBytesInUse FROM Win32_PerfFormattedData_PerfOS_Memory",r=>ram=Number(r,"PercentCommittedBytesInUse"));
        Query("SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine",r=>
        {
            var name=r["Name"]?.ToString()??"";
            var n=Number(r,"UtilizationPercentage");
            // Peak engine utilization, not sum of unrelated engines/adapters.
            if(n is double v && name.EndsWith("engtype_3D",StringComparison.OrdinalIgnoreCase)) gpu=Math.Max(gpu??0,v);
            if(n is double d && name.EndsWith("engtype_VideoDecode",StringComparison.OrdinalIgnoreCase)) video=Math.Max(video??0,d);
        });
        Query("SELECT DedicatedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory",r=>
        { if(Number(r,"DedicatedUsage") is double n) vram=(vram??0)+n/1048576; });
        Query("SELECT DiskBytesPersec FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk WHERE Name='_Total'",r=>disk=Number(r,"DiskBytesPersec"));
        var processes=new Dictionary<string,double>(StringComparer.OrdinalIgnoreCase);
        Query("SELECT Name, PercentProcessorTime FROM Win32_PerfFormattedData_PerfProc_Process",r=>
        {
            var name=r["Name"]?.ToString()??"";
            if(name.StartsWith("VPinball",StringComparison.OrdinalIgnoreCase)||name.StartsWith("PinUP",StringComparison.OrdinalIgnoreCase)
                ||name.StartsWith("B2S",StringComparison.OrdinalIgnoreCase)||name.StartsWith("Dmd",StringComparison.OrdinalIgnoreCase)
                ||name.StartsWith("VPinMAME",StringComparison.OrdinalIgnoreCase)||name.StartsWith("opentrack",StringComparison.OrdinalIgnoreCase)
                ||name.StartsWith("VPinPerformanceAI",StringComparison.OrdinalIgnoreCase)||name.StartsWith("PresentMon",StringComparison.OrdinalIgnoreCase))
                if(Number(r,"PercentProcessorTime") is double n) processes[name]=n/Math.Max(1,Environment.ProcessorCount);
        });
        double? cpuTemp=null,gpuTemp=null,gpuClock=null,gpuPower=null;
        // Optional sensors from an already running LibreHardwareMonitor WMI provider.
        // No driver installation, service changes, elevation or dependency on its availability.
        try
        {
            var monitors=Process.GetProcessesByName("LibreHardwareMonitor");
            bool available=monitors.Length>0;
            foreach(var p in monitors) p.Dispose();
            if(available)
            {
                using var sensorSearch=new ManagementObjectSearcher(@"root\LibreHardwareMonitor","SELECT Identifier, SensorType, Name, Value FROM Sensor");
                sensorSearch.Options.Timeout=TimeSpan.FromSeconds(1);
                using var sensorRows=sensorSearch.Get();
                foreach(ManagementObject sensor in sensorRows)
                {
                    using(sensor)
                    {
                        var id=sensor["Identifier"]?.ToString()??"";
                        var name=sensor["Name"]?.ToString()??"";
                        var type=sensor["SensorType"]?.ToString()??"";
                        if(Number(sensor,"Value") is not double value || !double.IsFinite(value)) continue;
                        bool isGpu=id.StartsWith("/gpu-",StringComparison.OrdinalIgnoreCase);
                        bool isCpu=id.Contains("/cpu/",StringComparison.OrdinalIgnoreCase)||id.StartsWith("/amdcpu",StringComparison.OrdinalIgnoreCase)||id.StartsWith("/intelcpu",StringComparison.OrdinalIgnoreCase);
                        if(type=="Temperature" && isCpu && (name.Contains("Package",StringComparison.OrdinalIgnoreCase)||name.Contains("Tctl",StringComparison.OrdinalIgnoreCase))) cpuTemp=Math.Max(cpuTemp??value,value);
                        if(type=="Temperature" && isGpu && name.Equals("GPU Core",StringComparison.OrdinalIgnoreCase)) gpuTemp=Math.Max(gpuTemp??value,value);
                        if(type=="Clock" && isGpu && name.Equals("GPU Core",StringComparison.OrdinalIgnoreCase)) gpuClock=Math.Max(gpuClock??value,value);
                        if(type=="Power" && isGpu && name.Contains("Package",StringComparison.OrdinalIgnoreCase)) gpuPower=Math.Max(gpuPower??value,value);
                    }
                }
            }
        }
        catch(Exception) {}
        return new(DateTimeOffset.UtcNow,cpu,peak,ram,gpu,video,vram,disk,processes) { CpuMHz=mhz, CpuTempC=cpuTemp, GpuTempC=gpuTemp, GpuMHz=gpuClock, GpuPowerW=gpuPower };
    }
}
