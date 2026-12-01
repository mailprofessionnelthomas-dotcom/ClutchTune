using System.Runtime.InteropServices;

namespace TuneOptimization.Core;

/// <summary>Appels Win32 utilisés par la détection et certaines optimisations.</summary>
internal static class Native
{
    // ---------- Mémoire ----------
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);

    public static (ulong Total, ulong Available) Memory()
    {
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? (m.ullTotalPhys, m.ullAvailPhys) : (0UL, 0UL);
    }

    // ---------- Écrans ----------
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public int StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public ushort dmSpecVersion;
        public ushort dmDriverVersion;
        public ushort dmSize;
        public ushort dmDriverExtra;
        public uint dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public uint dmDisplayOrientation;
        public uint dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public ushort dmLogPixels;
        public uint dmBitsPerPel;
        public uint dmPelsWidth;
        public uint dmPelsHeight;
        public uint dmDisplayFlags;
        public uint dmDisplayFrequency;
        public uint dmICMMethod;
        public uint dmICMIntent;
        public uint dmMediaType;
        public uint dmDitherType;
        public uint dmReserved1;
        public uint dmReserved2;
        public uint dmPanningWidth;
        public uint dmPanningHeight;
    }

    public const int ENUM_CURRENT_SETTINGS = -1;
    public const int DISPLAY_DEVICE_ATTACHED_TO_DESKTOP = 0x1;
    public const int DISPLAY_DEVICE_PRIMARY_DEVICE = 0x4;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplayDevices(string? lpDevice, uint iDevNum, ref DISPLAY_DEVICE lpDisplayDevice, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DEVMODE devMode);

    public static DEVMODE NewDevMode() => new() { dmSize = (ushort)Marshal.SizeOf<DEVMODE>(), dmDeviceName = "", dmFormName = "" };

    public static DISPLAY_DEVICE NewDisplayDevice() => new()
    {
        cb = Marshal.SizeOf<DISPLAY_DEVICE>(), DeviceName = "", DeviceString = "", DeviceID = "", DeviceKey = "",
    };

    // ---------- Souris / paramètres système ----------
    public const uint SPI_GETMOUSE = 0x0003;
    public const uint SPI_SETMOUSE = 0x0004;
    public const uint SPIF_UPDATEINIFILE = 0x01;
    public const uint SPIF_SENDCHANGE = 0x02;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, int[] pvParam, uint fWinIni);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam, uint flags, uint timeout, out UIntPtr result);

    /// <summary>Prévient les applications qu'un réglage a changé (WM_SETTINGCHANGE).</summary>
    public static void BroadcastSettingChange(string area)
    {
        try
        {
            SendMessageTimeout((IntPtr)0xffff, 0x001A, UIntPtr.Zero, area, 0x0002, 3000, out _);
        }
        catch
        {
            // sans importance
        }
    }

    // ---------- Corbeille ----------
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    public static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    // ---------- GPU : planification matérielle (HAGS) ----------
    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ADAPTERINFO
    {
        public uint hAdapter;
        public uint LuidLow;
        public int LuidHigh;
        public uint NumOfSources;
        public int bPrecisePresentRegionsPreferred;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_ENUMADAPTERS2
    {
        public uint NumAdapters;
        public IntPtr pAdapters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_QUERYADAPTERINFO
    {
        public uint hAdapter;
        public int Type;
        public IntPtr pPrivateDriverData;
        public uint PrivateDriverDataSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct D3DKMT_CLOSEADAPTER
    {
        public uint hAdapter;
    }

    [DllImport("gdi32.dll")] private static extern int D3DKMTEnumAdapters2(ref D3DKMT_ENUMADAPTERS2 p);
    [DllImport("gdi32.dll")] private static extern int D3DKMTQueryAdapterInfo(ref D3DKMT_QUERYADAPTERINFO p);
    [DllImport("gdi32.dll")] private static extern int D3DKMTCloseAdapter(ref D3DKMT_CLOSEADAPTER p);

    private const int KMTQAITYPE_WDDM_2_7_CAPS = 70;

    /// <summary>Demande au pilote si HAGS est supporté / actif (null = inconnu).</summary>
    public static (bool? Supported, bool? Enabled) QueryHags()
    {
        try
        {
            var e = new D3DKMT_ENUMADAPTERS2();
            if (D3DKMTEnumAdapters2(ref e) != 0 || e.NumAdapters == 0) return (null, null);
            int size = Marshal.SizeOf<D3DKMT_ADAPTERINFO>();
            var buffer = Marshal.AllocHGlobal(size * (int)e.NumAdapters);
            try
            {
                e.pAdapters = buffer;
                if (D3DKMTEnumAdapters2(ref e) != 0) return (null, null);
                bool known = false, supported = false, enabled = false;
                for (int i = 0; i < e.NumAdapters; i++)
                {
                    var info = Marshal.PtrToStructure<D3DKMT_ADAPTERINFO>(buffer + i * size);
                    var caps = Marshal.AllocHGlobal(4);
                    try
                    {
                        Marshal.WriteInt32(caps, 0);
                        var q = new D3DKMT_QUERYADAPTERINFO
                        {
                            hAdapter = info.hAdapter,
                            Type = KMTQAITYPE_WDDM_2_7_CAPS,
                            pPrivateDriverData = caps,
                            PrivateDriverDataSize = 4,
                        };
                        if (D3DKMTQueryAdapterInfo(ref q) == 0)
                        {
                            known = true;
                            var v = (uint)Marshal.ReadInt32(caps);
                            supported |= (v & 1) != 0;
                            enabled |= (v & 2) != 0;
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(caps);
                        var c = new D3DKMT_CLOSEADAPTER { hAdapter = info.hAdapter };
                        D3DKMTCloseAdapter(ref c);
                    }
                }

                return known ? (supported, enabled) : (null, null);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch
        {
            return (null, null);
        }
    }

    // ---------- Alimentation ----------
    [DllImport("powrprof.dll")]
    private static extern uint CallNtPowerInformation(int level, IntPtr inBuf, uint inLen, IntPtr outBuf, uint outLen);

    /// <summary>Modern Standby (AoAc), batterie, capot : lus dans SYSTEM_POWER_CAPABILITIES.</summary>
    public static (bool ModernStandby, bool Batteries, bool Lid) PowerCapabilities()
    {
        const int size = 256;
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            for (int i = 0; i < size; i++) Marshal.WriteByte(buf, i, 0);
            if (CallNtPowerInformation(4, IntPtr.Zero, 0, buf, size) != 0) return (false, false, false);
            return (Marshal.ReadByte(buf, 20) != 0, Marshal.ReadByte(buf, 30) != 0, Marshal.ReadByte(buf, 2) != 0);
        }
        catch
        {
            return (false, false, false);
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }

    [DllImport("powrprof.dll", EntryPoint = "PowerSetActiveOverlayScheme")]
    private static extern uint PowerSetActiveOverlaySchemeNative(ref Guid overlay);

    public static bool SetActiveOverlay(Guid overlay)
    {
        try
        {
            return PowerSetActiveOverlaySchemeNative(ref overlay) == 0;
        }
        catch
        {
            return false;
        }
    }

    // ---------- CPU hybride (P-cores / E-cores) ----------
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLogicalProcessorInformationEx(int relationship, IntPtr buffer, ref uint returnedLength);

    public static bool IsHybridCpu()
    {
        try
        {
            uint len = 0;
            GetLogicalProcessorInformationEx(0, IntPtr.Zero, ref len);
            if (len == 0) return false;
            var buf = Marshal.AllocHGlobal((int)len);
            try
            {
                if (!GetLogicalProcessorInformationEx(0, buf, ref len)) return false;
                var classes = new HashSet<byte>();
                int offset = 0;
                while (offset < len)
                {
                    int relationship = Marshal.ReadInt32(buf, offset);
                    int recordSize = Marshal.ReadInt32(buf, offset + 4);
                    if (relationship == 0) classes.Add(Marshal.ReadByte(buf, offset + 9));
                    if (recordSize <= 0) break;
                    offset += recordSize;
                }

                return classes.Count > 1;
            }
            finally
            {
                Marshal.FreeHGlobal(buf);
            }
        }
        catch
        {
            return false;
        }
    }

    // ---------- Wi-Fi : configuration automatique (scan en arrière-plan) ----------
    [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint clientVersion, IntPtr reserved, out uint negotiatedVersion, out IntPtr handle);
    [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr handle, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanQueryInterface(IntPtr handle, ref Guid iface, int opCode, IntPtr reserved, out uint dataSize, out IntPtr data, out int valueType);
    [DllImport("wlanapi.dll")] private static extern uint WlanSetInterface(IntPtr handle, ref Guid iface, int opCode, uint dataSize, IntPtr data, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);

    private const int WLAN_INTF_OPCODE_AUTOCONF_ENABLED = 1;

    public static bool? GetWlanAutoConfig(Guid iface)
    {
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var h) != 0) return null;
            try
            {
                if (WlanQueryInterface(h, ref iface, WLAN_INTF_OPCODE_AUTOCONF_ENABLED, IntPtr.Zero, out _, out var data, out _) != 0)
                    return null;
                try
                {
                    return Marshal.ReadInt32(data) != 0;
                }
                finally
                {
                    WlanFreeMemory(data);
                }
            }
            finally
            {
                WlanCloseHandle(h, IntPtr.Zero);
            }
        }
        catch
        {
            return null;
        }
    }

    public static bool SetWlanAutoConfig(Guid iface, bool enabled)
    {
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out var h) != 0) return false;
            var p = Marshal.AllocHGlobal(4);
            try
            {
                Marshal.WriteInt32(p, enabled ? 1 : 0);
                return WlanSetInterface(h, ref iface, WLAN_INTF_OPCODE_AUTOCONF_ENABLED, 4, p, IntPtr.Zero) == 0;
            }
            finally
            {
                Marshal.FreeHGlobal(p);
                WlanCloseHandle(h, IntPtr.Zero);
            }
        }
        catch
        {
            return false;
        }
    }
}
