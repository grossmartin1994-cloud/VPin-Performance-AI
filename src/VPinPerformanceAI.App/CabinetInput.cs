using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace VPinPerformanceAI.App;

internal static class CabinetInput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct JoyInfo
    {
        public uint Size, Flags, X, Y, Z, R, U, V, Buttons, ButtonNumber, Pov, Reserved1, Reserved2;
    }
    [DllImport("winmm.dll")] private static extern uint joyGetNumDevs();
    [DllImport("winmm.dll")] private static extern uint joyGetPosEx(uint id, ref JoyInfo info);

    // WinMM compatible controllers, digital buttons only. No global hooks or input injection.
    internal static Dictionary<int, uint> Read()
    {
        var result = new Dictionary<int, uint>();
        for (uint i = 0; i < Math.Min(joyGetNumDevs(), 16u); i++)
        {
            var state = new JoyInfo { Size = (uint)Marshal.SizeOf<JoyInfo>(), Flags = 0x80 };
            if (joyGetPosEx(i, ref state) == 0) result[(int)i] = state.Buttons;
        }
        return result;
    }
    internal static string? FirstEdge(Dictionary<int, uint> previous, Dictionary<int, uint> current)
    {
        foreach (var (device, buttons) in current)
        {
            if (!previous.TryGetValue(device, out var old)) continue;
            uint edges = buttons & ~old;
            for (int bit = 0; bit < 32; bit++)
                if ((edges & (1u << bit)) != 0) return $"{device}:{bit}";
        }
        return null;
    }
}
