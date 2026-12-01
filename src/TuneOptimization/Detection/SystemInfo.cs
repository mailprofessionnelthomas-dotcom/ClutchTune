namespace TuneOptimization.Detection;

public enum GpuVendor { Unknown, Amd, Nvidia, Intel }

/// <summary>Tout ce que le programme sait de la machine après l'analyse.</summary>
public sealed class SystemInfo
{
    public DateTime DetectedAt { get; set; } = DateTime.Now;
    public bool IsAdmin { get; set; }
    public WindowsInfo Windows { get; set; } = new();
    public string MachineName { get; set; } = Environment.MachineName;

    public bool IsLaptop { get; set; }
    public bool ModernStandby { get; set; }
    public bool HasBattery { get; set; }

    public CpuInfo Cpu { get; set; } = new();
    public List<GpuInfo> Gpus { get; set; } = new();
    public RamInfo Ram { get; set; } = new();
    public List<DisplayInfo> Displays { get; set; } = new();
    public List<DiskInfo> Disks { get; set; } = new();
    public List<NetAdapterInfo> Adapters { get; set; } = new();
    public PeripheralInfo Peripherals { get; set; } = new();
    public SoftwareInfo Software { get; set; } = new();
    public SecurityInfo Security { get; set; } = new();
    public BoardInfo Board { get; set; } = new();
    public PowerInfo Power { get; set; } = new();

    public bool? HagsSupported { get; set; }
    public bool? HagsEnabled { get; set; }

    public GpuInfo? DedicatedGpu => Gpus.FirstOrDefault(g => !g.IsIntegrated);
    public bool HasDedicatedGpu => Gpus.Any(g => !g.IsIntegrated);
    public bool HasIntegratedAndDedicated => Gpus.Any(g => g.IsIntegrated) && Gpus.Any(g => !g.IsIntegrated);
    public NetAdapterInfo? ActiveEthernet => Adapters.FirstOrDefault(a => a.IsEthernet && a.IsUp);
    public NetAdapterInfo? ActiveWifi => Adapters.FirstOrDefault(a => a.IsWifi && a.IsUp);
    public bool UsesWifiOnly => ActiveWifi != null && ActiveEthernet == null;
}

public sealed class WindowsInfo
{
    public string ProductName { get; set; } = "";
    public string DisplayVersion { get; set; } = "";
    public int Build { get; set; }
    public int Ubr { get; set; }
    public string EditionId { get; set; } = "";
    public string InstallationType { get; set; } = "";

    public bool IsWindows11 => Build >= 22000 && !IsServer;
    public bool IsServer => InstallationType.Contains("Server", StringComparison.OrdinalIgnoreCase);
    public bool IsHome => EditionId.StartsWith("Core", StringComparison.OrdinalIgnoreCase);
    public bool IsEnterpriseOrEducation =>
        EditionId.Contains("Enterprise", StringComparison.OrdinalIgnoreCase) ||
        EditionId.Contains("Education", StringComparison.OrdinalIgnoreCase);

    public string FriendlyName
    {
        get
        {
            var name = IsServer ? ProductName : (Build >= 22000 ? "Windows 11" : "Windows 10");
            var edition = EditionId switch
            {
                "Core" or "CoreSingleLanguage" or "CoreCountrySpecific" => "Famille",
                "Professional" => "Pro",
                "ProfessionalWorkstation" => "Pro for Workstations",
                "Enterprise" => "Entreprise",
                "Education" => "Éducation",
                _ => EditionId,
            };
            return IsServer ? $"{name} (build {Build}.{Ubr})" : $"{name} {edition} {DisplayVersion} (build {Build}.{Ubr})";
        }
    }
}

public sealed class CpuInfo
{
    public string Name { get; set; } = "";
    public string Vendor { get; set; } = "";
    public int Cores { get; set; }
    public int Threads { get; set; }
    public bool IsHybrid { get; set; }
    public bool IsIntel => Vendor.Contains("Intel", StringComparison.OrdinalIgnoreCase);
    public bool IsAmd => Vendor.Contains("AMD", StringComparison.OrdinalIgnoreCase);
    public bool IsX3D => Name.Contains("X3D", StringComparison.OrdinalIgnoreCase);
    /// <summary>Ryzen X3D à deux CCD (7900X3D, 7950X3D, 9900X3D, 9950X3D…) : parking des cœurs AMD obligatoire.</summary>
    public bool IsX3DDualCcd => IsX3D && Cores > 8;
}

public sealed class GpuInfo
{
    public string Name { get; set; } = "";
    public GpuVendor Vendor { get; set; }
    public bool IsIntegrated { get; set; }
    public string PnpId { get; set; } = "";
    public string DriverVersion { get; set; } = "";
    public DateTime? DriverDate { get; set; }
    public string Family { get; set; } = "";
    public bool SupportsReBar { get; set; }
    public bool ReBarCritical { get; set; }
    public bool SupportsAntiLag2 { get; set; }
    public bool IsAmdLegacy { get; set; }
    public long MaxBarMb { get; set; }
    public bool? ReBarActive { get; set; }
}

public sealed class RamModule
{
    public string Locator { get; set; } = "";
    public string Bank { get; set; } = "";
    public double CapacityGb { get; set; }
    public int Speed { get; set; }
    public int ConfiguredSpeed { get; set; }
    public string PartNumber { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public int SmbiosType { get; set; }
}

public sealed class RamInfo
{
    public List<RamModule> Modules { get; set; } = new();
    public double TotalGb { get; set; }
    public string Type { get; set; } = "";
    public int ConfiguredSpeed { get; set; }
    public int? RatedSpeed { get; set; }
    public string RatedSpeedSource { get; set; } = "";
    /// <summary>"single", "dual", "unknown"</summary>
    public string Channels { get; set; } = "unknown";
}

public sealed class DisplayInfo
{
    public string DeviceName { get; set; } = "";
    public string MonitorName { get; set; } = "";
    public string AdapterName { get; set; } = "";
    public bool Primary { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public int CurrentHz { get; set; }
    public int MaxHz { get; set; }
}

public sealed class DiskInfo
{
    public int Number { get; set; }
    public string Model { get; set; } = "";
    /// <summary>"SSD", "HDD", "Inconnu"</summary>
    public string Media { get; set; } = "Inconnu";
    /// <summary>"NVMe", "SATA", "USB", …</summary>
    public string Bus { get; set; } = "";
    public double SizeGb { get; set; }
    public List<char> Letters { get; set; } = new();
}

public sealed class NetAdapterInfo
{
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public string Guid { get; set; } = "";
    public int IfIndex { get; set; }
    public bool IsWifi { get; set; }
    public bool IsEthernet { get; set; }
    public bool IsUp { get; set; }
    public long SpeedBps { get; set; }
    public bool? FullDuplex { get; set; }
    public string Vendor { get; set; } = "";
    public string PnpId { get; set; } = "";
    /// <summary>Chemin sous HKLM de la clé de classe du pilote (réglages avancés).</summary>
    public string ClassKey { get; set; } = "";
    public List<string> DnsServers { get; set; } = new();
    public string Gateway { get; set; } = "";
}

public sealed class PeripheralInfo
{
    public bool HasBluetoothRadio { get; set; }
    public bool HasPhysicalPrinter { get; set; }
    public List<string> PhysicalPrinters { get; set; } = new();
    public bool HasBiometric { get; set; }
    public bool HasSmartCardReader { get; set; }
    public bool HasXboxController { get; set; }
    public bool HasNpu { get; set; }
}

public sealed class StartupEntry
{
    public string Name { get; set; } = "";
    public string Command { get; set; } = "";
    /// <summary>HKCU_RUN, HKLM_RUN, HKLM_RUN32, USER_FOLDER, COMMON_FOLDER</summary>
    public string Location { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>"recommande" (à couper), "neutre" (à toi de voir), "systeme" (à garder)</summary>
    public string Advice { get; set; } = "neutre";
    public string AdviceText { get; set; } = "";
    public bool IsRecorder { get; set; }
}

public sealed class GameEntry
{
    public string Name { get; set; } = "";
    public string Launcher { get; set; } = "";
    public string InstallDir { get; set; } = "";
    public string? Exe { get; set; }
}

public sealed class SoftwareInfo
{
    public List<string> AntiCheats { get; set; } = new();
    public bool HasFaceitOrVanguard { get; set; }
    public List<string> VirtualizationUsers { get; set; } = new();
    public HashSet<string> Appx { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool XboxAppInstalled => Appx.Contains("Microsoft.GamingApp");
    public bool EdgeInstalled { get; set; }
    public bool EdgeIsDefaultBrowser { get; set; }
    public bool WingetAvailable { get; set; }
    public bool OneDriveInstalled { get; set; }
    public bool IsInsider { get; set; }
    public List<string> OldOptimizers { get; set; } = new();
    public List<string> Recorders { get; set; } = new();
    public List<string> InstalledPrograms { get; set; } = new();
    public List<StartupEntry> Startup { get; set; } = new();
    public List<GameEntry> Games { get; set; } = new();
    public HashSet<string> Services { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ServiceDisplayNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ScheduledTasks { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public bool HasAmdDvr { get; set; }
}

public sealed class SecurityInfo
{
    public bool? TpmPresent { get; set; }
    public string TpmVersion { get; set; } = "";
    public bool? SecureBoot { get; set; }
    /// <summary>0 = désactivé, 1 = activé mais pas en cours, 2 = en cours</summary>
    public int VbsStatus { get; set; }
    public bool HvciRunning { get; set; }
    public bool IommuAvailable { get; set; }
    public bool HypervisorSupportAvailable { get; set; }
    public bool VirtualizationFirmwareEnabled { get; set; }
    public bool VbsUefiLocked { get; set; }
    public bool? BitLockerOn { get; set; }
}

public sealed class BoardInfo
{
    public string Manufacturer { get; set; } = "";
    public string Product { get; set; } = "";
    public string BiosVersion { get; set; } = "";
    public DateTime? BiosDate { get; set; }
}

public sealed class PowerInfo
{
    public string ActiveGuid { get; set; } = "";
    public string ActiveName { get; set; } = "";
    public bool IsThirdParty { get; set; }
}
