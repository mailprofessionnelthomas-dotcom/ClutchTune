using System.Globalization;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using TuneOptimization.Core;

namespace TuneOptimization.Detection;

/// <summary>Analyse complète de la machine, uniquement avec des API Windows (aucun outil tiers).</summary>
public static class SystemDetector
{
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const StringComparison OIC = StringComparison.OrdinalIgnoreCase;

    public static SystemInfo Detect(IProgress<string>? progress = null)
    {
        var s = new SystemInfo { IsAdmin = Elevation.IsAdmin };
        Log.Info($"Analyse du PC (droits admin : {(s.IsAdmin ? "oui" : "non")})");

        Step(progress, "Version de Windows", () => s.Windows = DetectWindows());
        Step(progress, "Format du PC", () => DetectFormFactor(s));
        Step(progress, "Processeur", () => s.Cpu = DetectCpu());
        Step(progress, "Carte graphique", () => DetectGpus(s));
        Step(progress, "Mémoire vive", () => s.Ram = DetectRam());
        Step(progress, "Écrans", () => s.Displays = DetectDisplays());
        Step(progress, "Stockage", () => s.Disks = DetectDisks());
        Step(progress, "Cartes réseau", () => s.Adapters = DetectAdapters());
        Step(progress, "Périphériques", () => s.Peripherals = DetectPeripherals());
        Step(progress, "Sécurité (TPM, Secure Boot, VBS)", () => s.Security = DetectSecurity(s.IsAdmin));
        Step(progress, "Carte mère et BIOS", () => s.Board = DetectBoard());
        Step(progress, "Plan d'alimentation", () => s.Power = DetectPower());
        Step(progress, "Logiciels installés", () => s.Software = DetectSoftware(s));
        Step(progress, "Jeux installés", () => s.Software.Games = GameLibraries.Find());

        Log.Info($"PC : {s.Windows.FriendlyName} | {s.Cpu.Name} | {string.Join(" + ", s.Gpus.Select(g => g.Name))} | " +
                 $"{s.Ram.TotalGb:0} Go {s.Ram.Type} à {s.Ram.ConfiguredSpeed} MHz | {(s.IsLaptop ? "portable" : "fixe")}");
        return s;
    }

    private static void Step(IProgress<string>? progress, string label, Action action)
    {
        progress?.Report(label);
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error($"Détection « {label} »", ex);
        }
    }

    // ---------------------------------------------------------------- Windows
    public static WindowsInfo DetectWindows()
    {
        const string cv = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        var w = new WindowsInfo
        {
            ProductName = Reg.Str("HKLM", cv, "ProductName") ?? "",
            DisplayVersion = Reg.Str("HKLM", cv, "DisplayVersion") ?? Reg.Str("HKLM", cv, "ReleaseId") ?? "",
            EditionId = Reg.Str("HKLM", cv, "EditionID") ?? "",
            InstallationType = Reg.Str("HKLM", cv, "InstallationType") ?? "",
            Ubr = Reg.Dword("HKLM", cv, "UBR") ?? 0,
        };
        w.Build = int.TryParse(Reg.Str("HKLM", cv, "CurrentBuildNumber") ?? Reg.Str("HKLM", cv, "CurrentBuild"), out var b)
            ? b
            : Environment.OSVersion.Version.Build;
        return w;
    }

    // ---------------------------------------------------------------- Format
    private static void DetectFormFactor(SystemInfo s)
    {
        var caps = Native.PowerCapabilities();
        s.ModernStandby = caps.ModernStandby;
        s.HasBattery = caps.Batteries || Wmi.Query(@"root\cimv2", "SELECT Name FROM Win32_Battery").Count > 0;
        var chassis = Wmi.Query(@"root\cimv2", "SELECT ChassisTypes FROM Win32_SystemEnclosure")
            .SelectMany(o => Wmi.IntArray(o, "ChassisTypes")).ToList();
        int[] laptop = { 8, 9, 10, 11, 12, 14, 18, 21, 30, 31, 32 };
        s.IsLaptop = chassis.Any(laptop.Contains) || (caps.Batteries && caps.Lid);
    }

    // ---------------------------------------------------------------- CPU
    private static CpuInfo DetectCpu()
    {
        var c = new CpuInfo();
        var o = Wmi.Query(@"root\cimv2", "SELECT Name, Manufacturer, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor").FirstOrDefault();
        if (o != null)
        {
            c.Name = Regex.Replace(Wmi.Str(o, "Name"), @"\s+", " ");
            var vendor = Wmi.Str(o, "Manufacturer");
            c.Vendor = vendor.Contains("AMD", OIC) ? "AMD" : vendor.Contains("Intel", OIC) ? "Intel" : vendor;
            c.Cores = (int)Wmi.Long(o, "NumberOfCores");
            c.Threads = (int)Wmi.Long(o, "NumberOfLogicalProcessors");
        }

        c.IsHybrid = Native.IsHybridCpu();
        return c;
    }

    // ---------------------------------------------------------------- GPU
    private static void DetectGpus(SystemInfo s)
    {
        foreach (var o in Wmi.Query(@"root\cimv2", "SELECT Name, PNPDeviceID, DriverVersion, DriverDate FROM Win32_VideoController"))
        {
            var pnp = Wmi.Str(o, "PNPDeviceID");
            if (!pnp.StartsWith(@"PCI\", OIC)) continue;
            var g = new GpuInfo
            {
                Name = Wmi.Str(o, "Name"),
                PnpId = pnp,
                DriverVersion = Wmi.Str(o, "DriverVersion"),
                DriverDate = Wmi.Date(o, "DriverDate"),
                Vendor = pnp.Contains("VEN_1002", OIC) ? GpuVendor.Amd
                    : pnp.Contains("VEN_10DE", OIC) ? GpuVendor.Nvidia
                    : pnp.Contains("VEN_8086", OIC) ? GpuVendor.Intel
                    : GpuVendor.Unknown,
            };
            if (g.Vendor == GpuVendor.Unknown) continue;
            ClassifyGpu(g);
            g.MaxBarMb = MaxBarMb(pnp);
            g.ReBarActive = g.MaxBarMb <= 0 ? null : g.MaxBarMb > 512;
            s.Gpus.Add(g);
        }

        var (supported, enabled) = Native.QueryHags();
        s.HagsSupported = supported;
        s.HagsEnabled = enabled;
    }

    public static void ClassifyGpu(GpuInfo g)
    {
        var n = g.Name;
        switch (g.Vendor)
        {
            case GpuVendor.Amd:
                if (!Regex.IsMatch(n, @"\bRX\b|Radeon\s*(Pro|VII)|FirePro|Frontier", I))
                {
                    g.IsIntegrated = true;
                    g.Family = "Radeon intégré (APU)";
                    g.SupportsAntiLag2 = Regex.IsMatch(n, @"Radeon\s*(6[0-9]0M|7[0-9]0M|8[0-9]0[MS]?)", I);
                }
                else if (Regex.IsMatch(n, @"RX\s*(4[6-9]0|5[4-9]0)\b", I))
                {
                    g.Family = "Polaris (GCN 4)";
                    g.IsAmdLegacy = true;
                }
                else if (Regex.IsMatch(n, @"Vega|Radeon\s*VII", I))
                {
                    g.Family = "Vega (GCN 5)";
                    g.IsAmdLegacy = true;
                }
                else if (Regex.IsMatch(n, @"RX\s*5[3-7]00", I))
                {
                    g.Family = "RDNA 1";
                    g.SupportsReBar = g.SupportsAntiLag2 = true;
                }
                else if (Regex.IsMatch(n, @"RX\s*6[3-9]\d0", I))
                {
                    g.Family = "RDNA 2";
                    g.SupportsReBar = g.SupportsAntiLag2 = true;
                }
                else if (Regex.IsMatch(n, @"RX\s*7[6-9]\d0", I))
                {
                    g.Family = "RDNA 3";
                    g.SupportsReBar = g.SupportsAntiLag2 = true;
                }
                else if (Regex.IsMatch(n, @"RX\s*9\d{3}", I))
                {
                    g.Family = "RDNA 4";
                    g.SupportsReBar = g.SupportsAntiLag2 = true;
                }
                else
                {
                    g.Family = "Radeon";
                }

                break;

            case GpuVendor.Nvidia:
                var m = Regex.Match(n, @"RTX\s*(\d{2})\d{2}", I);
                if (m.Success)
                {
                    var gen = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
                    g.Family = $"GeForce RTX {gen}xx";
                    g.SupportsReBar = gen >= 30;
                }
                else
                {
                    g.Family = n.Contains("GTX", OIC) ? "GeForce GTX" : "NVIDIA";
                }

                break;

            case GpuVendor.Intel:
                if (Regex.IsMatch(n, @"Arc.*\b[AB]\d{3}", I))
                {
                    g.Family = "Intel Arc";
                    g.SupportsReBar = g.ReBarCritical = true;
                }
                else
                {
                    g.IsIntegrated = true;
                    g.Family = "Intel intégré";
                }

                break;
        }
    }

    /// <summary>Plus grande fenêtre mémoire PCI du GPU. Au-delà de 512 Mo, Resizable BAR est actif.</summary>
    private static long MaxBarMb(string pnp)
    {
        var escaped = pnp.Replace(@"\", @"\\").Replace("\"", "\\\"");
        var ranges = Wmi.Query(@"root\cimv2",
            $"ASSOCIATORS OF {{Win32_PnPEntity.DeviceID=\"{escaped}\"}} WHERE ResultClass = Win32_DeviceMemoryAddress");
        ulong max = 0;
        foreach (var r in ranges)
        {
            var start = Wmi.ULong(r, "StartingAddress");
            var end = Wmi.ULong(r, "EndingAddress");
            if (end > start) max = Math.Max(max, end - start + 1);
        }

        return (long)(max / (1024 * 1024));
    }

    // ---------------------------------------------------------------- RAM
    private static RamInfo DetectRam()
    {
        var r = new RamInfo();
        foreach (var o in Wmi.Query(@"root\cimv2",
                     "SELECT Capacity, Speed, ConfiguredClockSpeed, PartNumber, Manufacturer, DeviceLocator, BankLabel, SMBIOSMemoryType FROM Win32_PhysicalMemory"))
        {
            r.Modules.Add(new RamModule
            {
                CapacityGb = Wmi.ULong(o, "Capacity") / 1073741824.0,
                Speed = (int)Wmi.Long(o, "Speed"),
                ConfiguredSpeed = (int)Wmi.Long(o, "ConfiguredClockSpeed"),
                PartNumber = Wmi.Str(o, "PartNumber"),
                Manufacturer = Wmi.Str(o, "Manufacturer"),
                Locator = Wmi.Str(o, "DeviceLocator"),
                Bank = Wmi.Str(o, "BankLabel"),
                SmbiosType = (int)Wmi.Long(o, "SMBIOSMemoryType"),
            });
        }

        if (r.Modules.Count == 0)
        {
            r.TotalGb = Native.Memory().Total / 1073741824.0;
            return r;
        }

        r.TotalGb = r.Modules.Sum(m => m.CapacityGb);
        var configured = r.Modules.Select(m => m.ConfiguredSpeed).Where(v => v > 0).ToList();
        r.ConfiguredSpeed = configured.Count > 0 ? configured.Min() : r.Modules.Max(m => m.Speed);
        r.Type = r.Modules[0].SmbiosType switch
        {
            24 => "DDR3",
            26 => "DDR4",
            30 => "LPDDR4",
            34 => "DDR5",
            35 => "LPDDR5",
            _ => "",
        };

        int? rated = null;
        foreach (var m in r.Modules)
        {
            var fromPart = RamSpeed.FromPartNumber(m.PartNumber);
            if (fromPart != null && (rated == null || fromPart > rated))
            {
                rated = fromPart;
                r.RatedSpeedSource = $"référence {m.PartNumber.Trim()}";
            }
        }

        var smbiosMax = r.Modules.Max(m => m.Speed);
        if (rated == null && smbiosMax > r.ConfiguredSpeed + 100)
        {
            rated = smbiosMax;
            r.RatedSpeedSource = "vitesse annoncée par la barrette";
        }

        r.RatedSpeed = rated;
        r.Channels = RamSpeed.Channels(r.Modules);
        return r;
    }

    // ---------------------------------------------------------------- Écrans
    private static List<DisplayInfo> DetectDisplays()
    {
        var names = MonitorNames();
        var list = new List<DisplayInfo>();
        for (uint i = 0; i < 32; i++)
        {
            var dd = Native.NewDisplayDevice();
            if (!Native.EnumDisplayDevices(null, i, ref dd, 0)) break;
            if ((dd.StateFlags & Native.DISPLAY_DEVICE_ATTACHED_TO_DESKTOP) == 0) continue;

            var d = new DisplayInfo
            {
                DeviceName = dd.DeviceName,
                AdapterName = dd.DeviceString,
                Primary = (dd.StateFlags & Native.DISPLAY_DEVICE_PRIMARY_DEVICE) != 0,
            };

            var mon = Native.NewDisplayDevice();
            if (Native.EnumDisplayDevices(dd.DeviceName, 0, ref mon, 0))
            {
                d.MonitorName = mon.DeviceString;
                var code = mon.DeviceID.Split('\\').Skip(1).FirstOrDefault();
                if (code != null && names.TryGetValue(code, out var friendly)) d.MonitorName = friendly;
            }

            var cur = Native.NewDevMode();
            if (Native.EnumDisplaySettings(dd.DeviceName, Native.ENUM_CURRENT_SETTINGS, ref cur))
            {
                d.Width = (int)cur.dmPelsWidth;
                d.Height = (int)cur.dmPelsHeight;
                d.CurrentHz = (int)cur.dmDisplayFrequency;
            }

            var max = d.CurrentHz;
            for (int m = 0; m < 10000; m++)
            {
                var dm = Native.NewDevMode();
                if (!Native.EnumDisplaySettings(dd.DeviceName, m, ref dm)) break;
                if (dm.dmPelsWidth == d.Width && dm.dmPelsHeight == d.Height && dm.dmDisplayFrequency > max && dm.dmDisplayFrequency < 1000)
                    max = (int)dm.dmDisplayFrequency;
            }

            d.MaxHz = max;
            list.Add(d);
        }

        return list;
    }

    private static Dictionary<string, string> MonitorNames()
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var o in Wmi.Query(@"root\wmi", "SELECT InstanceName, UserFriendlyName FROM WmiMonitorID"))
        {
            try
            {
                var inst = Wmi.Str(o, "InstanceName");
                var code = inst.Split('\\').Skip(1).FirstOrDefault();
                if (code == null || o["UserFriendlyName"] is not ushort[] chars) continue;
                var name = new string(chars.TakeWhile(c => c != 0).Select(c => (char)c).ToArray()).Trim();
                if (name.Length > 0) dict[code] = name;
            }
            catch
            {
                // nom d'écran facultatif
            }
        }

        return dict;
    }

    // ---------------------------------------------------------------- Disques
    private static List<DiskInfo> DetectDisks()
    {
        const string ns = @"root\Microsoft\Windows\Storage";
        var disks = new List<DiskInfo>();
        foreach (var o in Wmi.Query(ns, "SELECT DeviceId, FriendlyName, MediaType, BusType, Size FROM MSFT_PhysicalDisk"))
        {
            int.TryParse(Wmi.Str(o, "DeviceId"), out var number);
            var media = (int)Wmi.Long(o, "MediaType") switch { 3 => "HDD", 4 => "SSD", 5 => "SSD", _ => "Inconnu" };
            var bus = (int)Wmi.Long(o, "BusType") switch
            {
                17 => "NVMe",
                11 => "SATA",
                7 => "USB",
                10 => "SAS",
                8 => "RAID",
                3 => "ATA",
                1 => "SCSI",
                14 or 15 => "Virtuel",
                _ => "Autre",
            };
            if (media == "Inconnu" && bus == "NVMe") media = "SSD";
            disks.Add(new DiskInfo
            {
                Number = number,
                Model = Wmi.Str(o, "FriendlyName"),
                Media = media,
                Bus = bus,
                SizeGb = Wmi.ULong(o, "Size") / 1e9,
            });
        }

        foreach (var p in Wmi.Query(ns, "SELECT DiskNumber, DriveLetter FROM MSFT_Partition"))
        {
            var letter = Wmi.Long(p, "DriveLetter");
            if (letter < 65 || letter > 90) continue;
            disks.FirstOrDefault(d => d.Number == (int)Wmi.Long(p, "DiskNumber"))?.Letters.Add((char)letter);
        }

        return disks;
    }

    // ---------------------------------------------------------------- Réseau
    public const string NetClass = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e972-e325-11ce-bfc1-08002be10318}";

    public static List<NetAdapterInfo> DetectAdapters()
    {
        var list = new List<NetAdapterInfo>();
        foreach (var o in Wmi.Query(@"root\StandardCimv2",
                     "SELECT Name, InterfaceDescription, InterfaceGuid, InterfaceIndex, MediaConnectState, Speed, FullDuplex, HardwareInterface, Virtual, NdisPhysicalMedium, PnPDeviceID FROM MSFT_NetAdapter"))
        {
            if (Wmi.Bool(o, "HardwareInterface") != true || Wmi.Bool(o, "Virtual") == true) continue;
            var medium = (int)Wmi.Long(o, "NdisPhysicalMedium", -1);
            if (medium == 10) continue; // Bluetooth PAN
            var a = new NetAdapterInfo
            {
                Name = Wmi.Str(o, "Name"),
                Description = Wmi.Str(o, "InterfaceDescription"),
                Guid = Wmi.Str(o, "InterfaceGuid"),
                IfIndex = (int)Wmi.Long(o, "InterfaceIndex"),
                IsUp = Wmi.Long(o, "MediaConnectState") == 1,
                SpeedBps = (long)Wmi.ULong(o, "Speed"),
                FullDuplex = Wmi.Bool(o, "FullDuplex"),
                PnpId = Wmi.Str(o, "PnPDeviceID"),
            };
            a.IsWifi = medium is 1 or 9;
            a.IsEthernet = medium == 14;
            if (!a.IsWifi && !a.IsEthernet) continue;
            a.Vendor = NicVendor(a.PnpId, a.Description);
            a.ClassKey = FindClassKey(a.Guid);
            var ifKey = $@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{a.Guid}";
            var dns = Reg.Str("HKLM", ifKey, "NameServer");
            if (string.IsNullOrWhiteSpace(dns)) dns = Reg.Str("HKLM", ifKey, "DhcpNameServer");
            a.DnsServers = (dns ?? "").Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            a.Gateway = FirstMulti("HKLM", ifKey, "DefaultGateway") ?? FirstMulti("HKLM", ifKey, "DhcpDefaultGateway") ?? "";
            list.Add(a);
        }

        return list;
    }

    private static string? FirstMulti(string hive, string path, string name)
    {
        var v = Reg.Read(hive, path, name);
        if (!v.Exists || v.Data == null) return null;
        if (v.Kind == Microsoft.Win32.RegistryValueKind.MultiString)
        {
            var arr = System.Text.Json.JsonSerializer.Deserialize<string[]>(v.Data) ?? Array.Empty<string>();
            return arr.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        }

        return string.IsNullOrWhiteSpace(v.Data) ? null : v.Data;
    }

    private static string NicVendor(string pnp, string description)
    {
        if (description.Contains("Killer", OIC)) return "Killer";
        if (pnp.Contains("VEN_8086", OIC) || pnp.Contains("VID_8086", OIC)) return "Intel";
        if (pnp.Contains("VEN_10EC", OIC) || pnp.Contains("VID_0BDA", OIC)) return "Realtek";
        if (pnp.Contains("VEN_1969", OIC)) return "Killer/Atheros";
        if (pnp.Contains("VEN_1D6A", OIC)) return "Marvell/Aquantia";
        if (pnp.Contains("VEN_14E4", OIC)) return "Broadcom";
        if (pnp.Contains("VEN_14C3", OIC)) return "MediaTek";
        if (pnp.Contains("VEN_17CB", OIC)) return "Qualcomm";
        return "Autre";
    }

    public static string FindClassKey(string guid)
    {
        foreach (var sub in Reg.SubKeys("HKLM", NetClass))
        {
            if (!Regex.IsMatch(sub, @"^\d{4}$")) continue;
            var id = Reg.Str("HKLM", $@"{NetClass}\{sub}", "NetCfgInstanceId");
            if (string.Equals(id, guid, OIC)) return $@"{NetClass}\{sub}";
        }

        return "";
    }

    // ---------------------------------------------------------------- Périphériques
    private static PeripheralInfo DetectPeripherals()
    {
        var p = new PeripheralInfo();
        foreach (var e in Wmi.Query(@"root\cimv2", "SELECT PNPClass, DeviceID, Service FROM Win32_PnPEntity"))
        {
            var cls = Wmi.Str(e, "PNPClass");
            var id = Wmi.Str(e, "DeviceID");
            var svc = Wmi.Str(e, "Service");
            if (cls.Equals("Bluetooth", OIC) &&
                (id.StartsWith(@"USB\", OIC) || id.StartsWith(@"PCI\", OIC) || id.StartsWith(@"ACPI\", OIC) ||
                 id.StartsWith(@"SDIO\", OIC) || id.StartsWith(@"UART\", OIC)))
                p.HasBluetoothRadio = true;
            if (cls.Equals("Biometric", OIC)) p.HasBiometric = true;
            if (cls.Equals("SmartCardReader", OIC)) p.HasSmartCardReader = true;
            if (cls.Equals("ComputeAccelerator", OIC)) p.HasNpu = true;
            if (svc.Equals("xboxgip", OIC) || svc.Equals("xusb22", OIC) || svc.Equals("dc1-controller", OIC) ||
                svc.Equals("xinputhid", OIC) || cls.Equals("XboxComposite", OIC) || cls.Equals("XnaComposite", OIC))
                p.HasXboxController = true;
        }

        foreach (var pr in Wmi.Query(@"root\cimv2", "SELECT Name, PortName, DriverName FROM Win32_Printer"))
        {
            var name = Wmi.Str(pr, "Name");
            var port = Wmi.Str(pr, "PortName");
            var driver = Wmi.Str(pr, "DriverName");
            var isVirtual = port.Equals("PORTPROMPT:", OIC) || port.Equals("nul:", OIC) || port.StartsWith("SHRFAX", OIC) ||
                            driver.StartsWith("Microsoft", OIC) || name.Contains("OneNote", OIC) || name.Contains("PDF", OIC) ||
                            name.Contains("XPS", OIC) || name.Contains("Fax", OIC);
            if (!isVirtual) p.PhysicalPrinters.Add(name);
        }

        p.HasPhysicalPrinter = p.PhysicalPrinters.Count > 0;
        return p;
    }

    // ---------------------------------------------------------------- Sécurité
    private static SecurityInfo DetectSecurity(bool isAdmin)
    {
        var sec = new SecurityInfo();
        var sb = Reg.Dword("HKLM", @"SYSTEM\CurrentControlSet\Control\SecureBoot\State", "UEFISecureBootEnabled");
        sec.SecureBoot = sb == null ? null : sb == 1;

        var dg = Wmi.Query(@"root\Microsoft\Windows\DeviceGuard", "SELECT * FROM Win32_DeviceGuard").FirstOrDefault();
        if (dg != null)
        {
            sec.VbsStatus = (int)Wmi.Long(dg, "VirtualizationBasedSecurityStatus");
            sec.HvciRunning = Wmi.IntArray(dg, "SecurityServicesRunning").Contains(2);
            var available = Wmi.IntArray(dg, "AvailableSecurityProperties");
            sec.IommuAvailable = available.Contains(3);
            sec.HypervisorSupportAvailable = available.Contains(1);
        }

        var cpu = Wmi.Query(@"root\cimv2", "SELECT VirtualizationFirmwareEnabled FROM Win32_Processor").FirstOrDefault();
        sec.VirtualizationFirmwareEnabled = cpu != null && Wmi.Bool(cpu, "VirtualizationFirmwareEnabled") == true;
        var cs = Wmi.Query(@"root\cimv2", "SELECT HypervisorPresent FROM Win32_ComputerSystem").FirstOrDefault();
        if (cs != null && Wmi.Bool(cs, "HypervisorPresent") == true) sec.VirtualizationFirmwareEnabled = true;

        sec.VbsUefiLocked =
            Reg.Dword("HKLM", @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "Locked") == 1 ||
            Reg.Dword("HKLM", @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Locked") == 1;

        if (isAdmin)
        {
            var tpm = Wmi.Query(@"root\cimv2\Security\MicrosoftTpm", "SELECT * FROM Win32_Tpm").FirstOrDefault();
            sec.TpmPresent = tpm != null;
            if (tpm != null) sec.TpmVersion = Wmi.Str(tpm, "SpecVersion").Split(',')[0].Trim();

            var systemDrive = Environment.GetEnvironmentVariable("SystemDrive") ?? "C:";
            var vol = Wmi.Query(@"root\cimv2\Security\MicrosoftVolumeEncryption", "SELECT DriveLetter, ProtectionStatus FROM Win32_EncryptableVolume")
                .FirstOrDefault(v => Wmi.Str(v, "DriveLetter").Equals(systemDrive, OIC));
            sec.BitLockerOn = vol != null && Wmi.Long(vol, "ProtectionStatus") == 1;
        }

        return sec;
    }

    // ---------------------------------------------------------------- Carte mère
    private static BoardInfo DetectBoard()
    {
        var b = new BoardInfo();
        var bb = Wmi.Query(@"root\cimv2", "SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        if (bb != null)
        {
            b.Manufacturer = Wmi.Str(bb, "Manufacturer");
            b.Product = Wmi.Str(bb, "Product");
        }

        var bios = Wmi.Query(@"root\cimv2", "SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
        if (bios != null)
        {
            b.BiosVersion = Wmi.Str(bios, "SMBIOSBIOSVersion");
            b.BiosDate = Wmi.Date(bios, "ReleaseDate");
        }

        return b;
    }

    // ---------------------------------------------------------------- Alimentation
    public static readonly HashSet<string> WindowsPlans = new(StringComparer.OrdinalIgnoreCase)
    {
        "381b4222-f694-41f0-9685-ff5bb260df2e", // Utilisation normale
        "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", // Hautes performances
        "a1841308-3541-4fab-bc81-f71556f20b4a", // Économie d'énergie
        "e9a42b02-d5df-448d-aa00-03f14749eb61", // Performances optimales (modèle)
    };

    public static PowerInfo DetectPower()
    {
        var p = new PowerInfo();
        var r = Proc.Run(Proc.Sys("powercfg.exe"), "/getactivescheme", 20_000);
        var m = Regex.Match(r.Out, @"([0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12})\s*\(([^)]*)\)", I);
        if (m.Success)
        {
            p.ActiveGuid = m.Groups[1].Value.ToLowerInvariant();
            p.ActiveName = m.Groups[2].Value.Trim();
        }

        p.IsThirdParty = !WindowsPlans.Contains(p.ActiveGuid) &&
                         p.ActiveGuid != Tweaks.PowerPlanAction.OurPlanGuid &&
                         Regex.IsMatch(p.ActiveName, @"hone|bitsum|atlas|revi|ghost|khorvie|calypto|muren|lasso|optimi|fps|gaming|esport|low latency", I);
        return p;
    }

    // ---------------------------------------------------------------- Logiciels
    private static readonly (string Service, string Name)[] AntiCheatServices =
    {
        ("FACEIT", "FACEIT Anti-Cheat"), ("FACEITService", "FACEIT Anti-Cheat"),
        ("vgc", "Riot Vanguard"), ("vgk", "Riot Vanguard"),
        ("EasyAntiCheat", "Easy Anti-Cheat"), ("EasyAntiCheat_EOS", "Easy Anti-Cheat"),
        ("BEService", "BattlEye"), ("BEDaisy", "BattlEye"),
        ("EAAntiCheatService", "EA Javelin"), ("ESEADriver2", "ESEA"), ("ESEAClient", "ESEA"),
        ("PnkBstrA", "PunkBuster"), ("npggsvc", "nProtect GameGuard"),
        ("mhyprot2", "HoYoverse"), ("mhyprot3", "HoYoverse"),
        ("AntiCheatExpert Service", "ACE (Tencent)"), ("ACE-BASE", "ACE (Tencent)"),
        ("atvi-randgrid_sr", "Ricochet (Call of Duty)"), ("xhunter1", "XIGNCODE3"),
    };

    private static readonly (string Pattern, string Name)[] OptimizerPatterns =
    {
        (@"^Hone\b", "Hone"), (@"Process Lasso", "Process Lasso"), (@"Razer Cortex", "Razer Cortex"),
        (@"Advanced SystemCare", "Advanced SystemCare"), (@"Wise Game Booster", "Wise Game Booster"),
        (@"^CCleaner", "CCleaner"), (@"^Optimizer\b", "Optimizer (hellzerg)"), (@"Game Fire", "Game Fire"),
        (@"WinOptimizer", "Ashampoo WinOptimizer"), (@"Glary Utilities", "Glary Utilities"),
        (@"BoostSpeed", "Auslogics BoostSpeed"), (@"Driver Booster", "Driver Booster"),
    };

    private static readonly (string Pattern, string Name)[] RecorderPatterns =
    {
        (@"\bMedal\b", "Medal (clips en continu)"), (@"Overwolf", "Overwolf (overlays et enregistreurs)"),
        (@"Outplayed", "Outplayed (enregistrement auto)"), (@"Insights Capture", "Insights Capture"),
        (@"NVIDIA app|GeForce Experience", "NVIDIA app (vérifie que « Instant Replay » est coupé)"),
        (@"SteelSeries GG", "SteelSeries GG (vérifie que « Moments » est coupé)"),
    };

    private static SoftwareInfo DetectSoftware(SystemInfo s)
    {
        var sw = new SoftwareInfo();

        try
        {
            foreach (var sc in ServiceController.GetServices())
            {
                sw.Services.Add(sc.ServiceName);
                sw.ServiceDisplayNames[sc.ServiceName] = sc.DisplayName;
                sc.Dispose();
            }

            foreach (var sc in ServiceController.GetDevices())
            {
                sw.Services.Add(sc.ServiceName);
                sc.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Liste des services : {ex.Message}");
        }

        foreach (var (svc, name) in AntiCheatServices)
        {
            if ((sw.Services.Contains(svc) || Reg.KeyExists("HKLM", $@"SYSTEM\CurrentControlSet\Services\{svc}")) &&
                !sw.AntiCheats.Contains(name))
                sw.AntiCheats.Add(name);
        }

        sw.HasFaceitOrVanguard = sw.AntiCheats.Any(a => a.StartsWith("FACEIT", OIC) || a.Contains("Vanguard", OIC));

        if (sw.Services.Contains("vmms")) sw.VirtualizationUsers.Add("Hyper-V");
        if (sw.Services.Contains("WslService") || sw.Services.Contains("LxssManager")) sw.VirtualizationUsers.Add("WSL");
        if (sw.Services.Contains("CmService") || File.Exists(Proc.Sys("WindowsSandbox.exe"))) sw.VirtualizationUsers.Add("Windows Sandbox");
        if (sw.Services.Contains("VBoxSDS")) sw.VirtualizationUsers.Add("VirtualBox");
        if (sw.Services.Contains("VMAuthdService")) sw.VirtualizationUsers.Add("VMware");
        if (sw.Services.Contains("com.docker.service")) sw.VirtualizationUsers.Add("Docker");

        var appx = Proc.PowerShell("Get-AppxPackage | ForEach-Object { $_.Name }", 90_000);
        foreach (var line in appx.Out.Split('\n'))
        {
            var n = line.Trim();
            if (n.Length > 0) sw.Appx.Add(n);
        }

        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        sw.EdgeInstalled = File.Exists(Path.Combine(pf86, @"Microsoft\Edge\Application\msedge.exe")) ||
                           File.Exists(Path.Combine(pf, @"Microsoft\Edge\Application\msedge.exe"));
        var progId = Reg.Str("HKCU", @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoice", "ProgId");
        sw.EdgeIsDefaultBrowser = progId == null || progId.StartsWith("MSEdge", OIC);
        sw.WingetAvailable = File.Exists(Path.Combine(localApp, @"Microsoft\WindowsApps\winget.exe"));
        sw.OneDriveInstalled = File.Exists(Path.Combine(localApp, @"Microsoft\OneDrive\OneDrive.exe")) ||
                               File.Exists(Path.Combine(pf, @"Microsoft OneDrive\OneDrive.exe"));
        sw.IsInsider = !string.IsNullOrEmpty(Reg.Str("HKLM", @"SOFTWARE\Microsoft\WindowsSelfHost\Applicability", "BranchName"));

        foreach (var (hive, path) in new[]
                 {
                     ("HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
                     ("HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
                     ("HKCU", @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
                 })
        {
            foreach (var sub in Reg.SubKeys(hive, path))
            {
                var name = Reg.Str(hive, $@"{path}\{sub}", "DisplayName");
                if (!string.IsNullOrWhiteSpace(name) && !sw.InstalledPrograms.Contains(name)) sw.InstalledPrograms.Add(name);
            }
        }

        foreach (var (pattern, name) in OptimizerPatterns)
            if (sw.InstalledPrograms.Any(p => Regex.IsMatch(p, pattern, I)) && !sw.OldOptimizers.Contains(name))
                sw.OldOptimizers.Add(name);
        if (Reg.KeyExists("HKLM", @"SOFTWARE\AtlasOS") || Directory.Exists(@"C:\Windows\AtlasModules")) sw.OldOptimizers.Add("Atlas OS");
        if (Reg.KeyExists("HKLM", @"SOFTWARE\Revision")) sw.OldOptimizers.Add("ReviOS");
        if (s.Power.IsThirdParty) sw.OldOptimizers.Add($"Plan d'alimentation tiers : « {s.Power.ActiveName} »");

        sw.HasAmdDvr = sw.InstalledPrograms.Any(p => p.Contains("AMD DVR", OIC));
        sw.Startup = StartupScanner.Scan();

        foreach (var (pattern, name) in RecorderPatterns)
        {
            var inPrograms = sw.InstalledPrograms.Any(p => Regex.IsMatch(p, pattern, I));
            var inStartup = sw.Startup.Any(e => e.Enabled && Regex.IsMatch(e.Name + " " + e.Command, pattern, I));
            if ((inPrograms || inStartup) && !sw.Recorders.Contains(name)) sw.Recorders.Add(name);
        }

        if (sw.HasAmdDvr) sw.Recorders.Add("AMD Software (vérifie que « Instant Replay » est coupé dans Adrenalin)");

        var tasks = Proc.Run(Proc.Sys("schtasks.exe"), "/Query /FO CSV /NH", 90_000);
        foreach (var line in tasks.Out.Split('\n'))
        {
            var m = Regex.Match(line, "^\"([^\"]+)\"");
            if (m.Success && m.Groups[1].Value.StartsWith('\\')) sw.ScheduledTasks.Add(m.Groups[1].Value);
        }

        return sw;
    }
}

/// <summary>Vitesse annoncée d'un kit RAM d'après sa référence, et détection du dual channel.</summary>
public static class RamSpeed
{
    public static int? FromPartNumber(string partNumber)
    {
        var p = partNumber.Trim().ToUpperInvariant();
        if (p.Length < 5) return null;

        // Kingston FURY / HyperX : KF432C16BB/8, KF560C40BBK2-32, HX432C16FB3/8
        var m = Regex.Match(p, @"^(?:KF|HX)[45](\d{2})C\d{2}");
        if (m.Success) return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 100;

        // Crucial Ballistix / Pro : BL2K8G32C16U4B, CP2K16G60C48U5
        m = Regex.Match(p, @"^(?:BL|CP)\d?K?\d{1,3}G(\d{2})C\d{2}");
        if (m.Success) return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 100;

        // Patriot Viper : PVS416G320C6K (3 chiffres × 10)
        m = Regex.Match(p, @"^PV\w?[45]\d{1,3}G(\d{3})C\d");
        if (m.Success) return int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 10;

        // ADATA XPG : AX4U320038G16A-...
        m = Regex.Match(p, @"^AX[45]U(\d{4})");
        if (m.Success) return Valid(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));

        // TeamGroup : TF3D416G3200HC16FDC01
        m = Regex.Match(p, @"(\d{4})HC\d{2}");
        if (m.Success) return Valid(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));

        // Corsair (CMK16GX4M2E3200C16), G.Skill (F4-3600C16D, F5-6000J3038F16GX2), génériques
        m = Regex.Match(p, @"(?<!\d)([2-9]\d{3})(?:CL|C|J)\d{2}");
        if (m.Success) return Valid(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture));

        return null;
    }

    private static int? Valid(int v) => v is >= 1600 and <= 10000 ? v : null;

    public static string Channels(List<RamModule> modules)
    {
        if (modules.Count == 0) return "unknown";
        if (modules.Count == 1) return "single";
        var letters = modules.Select(m => ChannelOf(m.Locator) ?? ChannelOf(m.Bank)).ToList();
        if (letters.Any(l => l == null)) return "unknown";
        return letters.Distinct().Count() > 1 ? "dual" : "single";
    }

    private static string? ChannelOf(string s)
    {
        var u = s.ToUpperInvariant();
        var m = Regex.Match(u, @"CHANNEL\s*([A-H])\b|CHANNEL\s*([A-H])-|CHANNEL([A-H])");
        if (m.Success) return m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value;
        m = Regex.Match(u, @"DIMM[_\s-]?([A-H])\d");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(u, @"^([A-H])\d$");
        if (m.Success) return m.Groups[1].Value;
        m = Regex.Match(u, @"CHANNEL\s*(\d)");
        return m.Success ? m.Groups[1].Value : null;
    }
}
