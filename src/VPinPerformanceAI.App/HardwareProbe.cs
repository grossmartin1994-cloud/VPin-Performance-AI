using System;
using System.Collections.Generic;
using System.Management;
using System.IO;
using System.Linq;
using Forms = System.Windows.Forms;

namespace VPinPerformanceAI.App;

internal static class HardwareProbe
{
    public static string[] Read(bool german)
    {
        string missing = german ? "Nicht verfügbar" : "Unavailable";
        var result = new List<string> { Environment.OSVersion.VersionString };
        void ReadClass(string label, string query, Func<ManagementObject, string> format)
        {
            try
            {
                using var search = new ManagementObjectSearcher(query);
                using var rows = search.Get();
                bool found = false;
                foreach (ManagementObject row in rows)
                {
                    using (row)
                    {
                        result.Add(label + ": " + format(row));
                        found = true;
                    }
                }
                if (!found) result.Add(label + ": " + missing);
            }
            catch (Exception) { result.Add(label + ": " + missing); }
        }
        ReadClass("CPU", "SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor",
            r => $"{r["Name"]} ({r["NumberOfCores"]}/{r["NumberOfLogicalProcessors"]})");
        ReadClass("GPU", "SELECT Name, DriverVersion FROM Win32_VideoController",
            r => $"{r["Name"]} / {r["DriverVersion"]}");
        ReadClass("RAM", "SELECT TotalPhysicalMemory FROM Win32_ComputerSystem",
            r => r["TotalPhysicalMemory"] is ulong bytes ? $"{bytes / 1073741824.0:F1} GiB" : missing);
        foreach (var screen in Forms.Screen.AllScreens)
            result.Add($"{screen.DeviceName}: {screen.Bounds.Width} × {screen.Bounds.Height} ({screen.Bounds.X}, {screen.Bounds.Y})");
        foreach (var root in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            var basePath = Path.Combine(root.RootDirectory.FullName, "vPinball");
            foreach (var name in new[] { "VisualPinball", "PinUPSystem" })
            {
                var path = Path.Combine(basePath, name);
                if (Directory.Exists(path)) result.Add(path);
            }
        }
        return result.ToArray();
    }
}
