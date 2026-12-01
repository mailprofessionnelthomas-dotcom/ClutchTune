using System.Globalization;
using System.Management;
using System.ServiceProcess;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using TuneOptimization.Core;
using Microsoft.Win32;

namespace TuneOptimization.Tweaks;

public enum StartMode { Auto = 2, Manual = 3, Disabled = 4, AutoDelayed = 5 }

/// <summary>Type de démarrage d'un service (sc.exe, repli registre pour les modèles de services utilisateur).</summary>
public sealed class ServiceAction : TweakAction
{
    public string Service { get; }
    public StartMode Target { get; }

    /// <summary>Si vrai, un état « plus strict » que la cible (ex. Désactivé quand on vise Manuel) est accepté tel quel.</summary>
    public bool AcceptStricter { get; init; } = true;

    public bool StartAfter { get; init; }

    public ServiceAction(string service, StartMode target)
    {
        Service = service;
        Target = target;
    }

    public override string Kind => "svc";

    public static string Label(StartMode m) => m switch
    {
        StartMode.Auto => "Automatique",
        StartMode.AutoDelayed => "Automatique (différé)",
        StartMode.Manual => "Manuel",
        StartMode.Disabled => "Désactivé",
        _ => m.ToString(),
    };

    private static string KeyOf(string service) => $@"SYSTEM\CurrentControlSet\Services\{service}";

    public static (bool Exists, StartMode Mode) ReadState(string service)
    {
        var start = Reg.Dword("HKLM", KeyOf(service), "Start");
        if (start == null) return (false, StartMode.Manual);
        var delayed = Reg.Dword("HKLM", KeyOf(service), "DelayedAutostart") == 1;
        var mode = start.Value switch
        {
            2 => delayed ? StartMode.AutoDelayed : StartMode.Auto,
            3 => StartMode.Manual,
            4 => StartMode.Disabled,
            _ => StartMode.Auto,
        };
        return (true, mode);
    }

    private static int Strictness(StartMode m) => m switch
    {
        StartMode.Auto => 0,
        StartMode.AutoDelayed => 1,
        StartMode.Manual => 2,
        StartMode.Disabled => 3,
        _ => 0,
    };

    public override string Describe() => $"Service « {Service} » → {Label(Target)}";

    public override string Current()
    {
        var (exists, mode) = ReadState(Service);
        return exists ? Label(mode) : "(absent)";
    }

    public override bool IsApplied()
    {
        var (exists, mode) = ReadState(Service);
        if (!exists) return true;
        if (mode == Target) return true;
        return AcceptStricter && Strictness(Target) >= 2 && Strictness(mode) > Strictness(Target);
    }

    public override ActionRecord Capture()
    {
        var (exists, mode) = ReadState(Service);
        return new ActionRecord
        {
            Kind = Kind,
            Description = Describe(),
            P = { ["service"] = Service, ["target"] = Target.ToString() },
            O = { ["exists"] = exists ? "1" : "0", ["mode"] = mode.ToString() },
        };
    }

    public override void Apply(ApplyContext ctx)
    {
        SetStart(Service, Target);
        if (Target == StartMode.Disabled) TryStop(Service);
        if (StartAfter && Target is StartMode.Auto or StartMode.AutoDelayed) TryStart(Service);
    }

    public static void SetStart(string service, StartMode mode)
    {
        var arg = mode switch
        {
            StartMode.Auto => "auto",
            StartMode.AutoDelayed => "delayed-auto",
            StartMode.Manual => "demand",
            StartMode.Disabled => "disabled",
            _ => "demand",
        };
        var r = Proc.Run(Proc.Sys("sc.exe"), $"config \"{service}\" start= {arg}", 30_000);
        if (r.Ok) return;

        // Modèles de services utilisateur (ex. BluetoothUserService) : sc refuse, le registre est pris en compte au redémarrage
        var start = mode switch { StartMode.Auto or StartMode.AutoDelayed => 2, StartMode.Manual => 3, _ => 4 };
        Reg.Write("HKLM", KeyOf(service), "Start", RegistryValueKind.DWord, start.ToString(CultureInfo.InvariantCulture));
        if (mode == StartMode.AutoDelayed)
            Reg.Write("HKLM", KeyOf(service), "DelayedAutostart", RegistryValueKind.DWord, "1");
        else if (mode == StartMode.Auto && Reg.Dword("HKLM", KeyOf(service), "DelayedAutostart") != null)
            Reg.Write("HKLM", KeyOf(service), "DelayedAutostart", RegistryValueKind.DWord, "0");
        Log.Warn($"sc.exe a refusé « {service} » ({r.All.Trim()}) : réglage écrit dans le registre, effectif au redémarrage.");
    }

    public static void TryStop(string service)
    {
        try
        {
            using var sc = new ServiceController(service);
            if (sc.Status == ServiceControllerStatus.Running && sc.CanStop)
            {
                sc.Stop();
                sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Arrêt du service {service} : {ex.Message} (il s'arrêtera au redémarrage)");
        }
    }

    public static void TryStart(string service)
    {
        try
        {
            using var sc = new ServiceController(service);
            if (sc.Status == ServiceControllerStatus.Stopped)
            {
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(20));
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Démarrage du service {service} : {ex.Message}");
        }
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        if (r.Orig("exists") != "1") return;
        var service = r.Get("service")!;
        var mode = Enum.Parse<StartMode>(r.Orig("mode")!);
        SetStart(service, mode);
        if (mode is StartMode.Auto or StartMode.AutoDelayed) TryStart(service);
    }

    public static bool AtOriginal(ActionRecord r)
    {
        if (r.Orig("exists") != "1") return true;
        var (exists, mode) = ReadState(r.Get("service")!);
        return exists && mode.ToString() == r.Orig("mode");
    }
}

/// <summary>Active ou désactive une tâche planifiée (schtasks.exe, état lu dans le XML de la tâche).</summary>
public sealed class TaskAction : TweakAction
{
    public string TaskPath { get; }
    public bool Enable { get; }

    public TaskAction(string taskPath, bool enable)
    {
        TaskPath = taskPath;
        Enable = enable;
    }

    public override string Kind => "task";
    public override string Describe() => $"Tâche planifiée « {TaskPath} » → {(Enable ? "activée" : "désactivée")}";

    public static bool? IsEnabled(string path)
    {
        var r = Proc.Run(Proc.Sys("schtasks.exe"), $"/Query /TN \"{path}\" /XML ONE", 30_000);
        if (!r.Ok) return null;
        try
        {
            var start = r.Out.IndexOf('<');
            if (start < 0) return null;
            var doc = XDocument.Parse(r.Out[start..]);
            var enabled = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Settings")?
                .Elements().FirstOrDefault(e => e.Name.LocalName == "Enabled")?.Value;
            return enabled == null || !enabled.Equals("false", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return null;
        }
    }

    public override string Current() => IsEnabled(TaskPath) switch { true => "activée", false => "désactivée", null => "(absente)" };
    public override bool IsApplied() => IsEnabled(TaskPath) is not { } e || e == Enable;

    public override ActionRecord Capture()
    {
        var e = IsEnabled(TaskPath);
        return new ActionRecord
        {
            Kind = Kind,
            Description = Describe(),
            P = { ["task"] = TaskPath, ["enable"] = Enable ? "1" : "0" },
            O = { ["exists"] = e == null ? "0" : "1", ["enabled"] = e == true ? "1" : "0" },
        };
    }

    public override void Apply(ApplyContext ctx) => Set(TaskPath, Enable);

    private static void Set(string path, bool enable)
    {
        var r = Proc.Run(Proc.Sys("schtasks.exe"), $"/Change /TN \"{path}\" {(enable ? "/Enable" : "/Disable")}", 30_000);
        if (!r.Ok) throw new InvalidOperationException($"schtasks : {r.All}");
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        if (r.Orig("exists") != "1") return;
        Set(r.Get("task")!, r.Orig("enabled") == "1");
    }

    public static bool AtOriginal(ActionRecord r) =>
        r.Orig("exists") != "1" || IsEnabled(r.Get("task")!) == (r.Orig("enabled") == "1");
}

public enum PlanMode { Ultimate, Balanced }

/// <summary>
/// Plan d'alimentation. Mode Ultimate : TuneOptimization crée sa propre copie du plan « Performances optimales »
/// (USB et PCIe sans économie d'énergie) et l'active ; l'annulation réactive l'ancien plan et supprime la copie.
/// </summary>
public sealed class PowerPlanAction : TweakAction
{
    public const string OurPlanGuid = "5c7a2f1e-0b3d-4c6a-9e8f-1a2b3c4d5e6f";
    public const string UltimateTemplate = "e9a42b02-d5df-448d-aa00-03f14749eb61";
    public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";

    private static readonly (string Sub, string Setting, int Value, string Label)[] OurValues =
    {
        ("2a737441-1930-4402-8d77-b2bebba308a3", "48e6b7a6-50f5-4782-a5d4-53bb8f07e226", 0, "Suspension sélective USB désactivée"),
        ("501a4d13-42af-4429-9fd1-a8218c268e20", "ee12f906-d277-404b-b6da-e5fa1a576df5", 0, "Économie d'énergie PCI Express désactivée"),
        ("19cbb8fa-5279-450e-9fac-8a3d5fedd0c1", "12bbebe6-58d6-4636-95bb-3217ef867c1a", 0, "Carte Wi-Fi en performances maximales"),
        ("0012ee47-9041-4b5d-9b77-535fba8b1442", "6738e2c4-e8a5-4a42-b16a-e040e769756e", 0, "Disques jamais mis en veille"),
    };

    public PlanMode Mode { get; }

    public PowerPlanAction(PlanMode mode) => Mode = mode;

    public override string Kind => "plan";

    public override string Describe() => Mode == PlanMode.Ultimate
        ? "Plan « TuneOptimization – Performances optimales » activé (" + string.Join(", ", OurValues.Select(v => v.Label.ToLowerInvariant())) + ")"
        : "Plan « Utilisation normale » activé (obligatoire pour le parking des cœurs des Ryzen X3D)";

    private static string PowerCfg => Proc.Sys("powercfg.exe");

    public static string ActiveGuid()
    {
        var r = Proc.Run(PowerCfg, "/getactivescheme", 20_000);
        var m = Regex.Match(r.Out, @"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", RegexOptions.IgnoreCase);
        return m.Success ? m.Value.ToLowerInvariant() : "";
    }

    public static bool Exists(string guid) =>
        Proc.Run(PowerCfg, "/list", 20_000).Out.Contains(guid, StringComparison.OrdinalIgnoreCase);

    private string TargetGuid => Mode == PlanMode.Ultimate ? OurPlanGuid : Balanced;

    public override string Current()
    {
        var p = Detection.SystemDetector.DetectPower();
        return p.ActiveName.Length > 0 ? p.ActiveName : p.ActiveGuid;
    }

    public override bool IsApplied() => ActiveGuid() == TargetGuid;

    public override ActionRecord Capture() => new()
    {
        Kind = Kind,
        Description = Describe(),
        P = { ["mode"] = Mode.ToString() },
        O = { ["active"] = ActiveGuid(), ["ourPlanExisted"] = Exists(OurPlanGuid) ? "1" : "0" },
    };

    public override void Apply(ApplyContext ctx)
    {
        if (Mode == PlanMode.Ultimate)
        {
            if (!Exists(OurPlanGuid))
            {
                var r = Proc.Run(PowerCfg, $"-duplicatescheme {UltimateTemplate} {OurPlanGuid}", 30_000);
                if (!r.Ok || !Exists(OurPlanGuid))
                {
                    Log.Warn("Modèle « Performances optimales » indisponible sur ce PC : copie de « Hautes performances » à la place.");
                    r = Proc.Run(PowerCfg, $"-duplicatescheme {HighPerformance} {OurPlanGuid}", 30_000);
                    if (!r.Ok || !Exists(OurPlanGuid)) throw new InvalidOperationException($"powercfg : {r.All}");
                }

                Proc.Run(PowerCfg, $"-changename {OurPlanGuid} \"TuneOptimization - Performances optimales\" \"Plan créé par TuneOptimization (supprimé si tu annules)\"", 20_000);
            }

            foreach (var (sub, setting, value, _) in OurValues)
                Proc.Run(PowerCfg, $"-setacvalueindex {OurPlanGuid} {sub} {setting} {value}", 20_000);
        }

        var a = Proc.Run(PowerCfg, $"-setactive {TargetGuid}", 20_000);
        if (!a.Ok) throw new InvalidOperationException($"powercfg -setactive : {a.All}");
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        var previous = r.Orig("active");
        if (string.IsNullOrEmpty(previous) || !Exists(previous)) previous = Balanced;
        var a = Proc.Run(PowerCfg, $"-setactive {previous}", 20_000);
        if (!a.Ok) throw new InvalidOperationException($"powercfg -setactive : {a.All}");
        if (r.Orig("ourPlanExisted") != "1" && Exists(OurPlanGuid))
            Proc.Run(PowerCfg, $"-delete {OurPlanGuid}", 20_000);
    }

    public static bool AtOriginal(ActionRecord r) =>
        ActiveGuid() == (r.Orig("active") ?? "") && (r.Orig("ourPlanExisted") == "1" || !Exists(OurPlanGuid));
}

/// <summary>Mode d'alimentation « Meilleures performances » sur secteur (portables / Modern Standby).</summary>
public sealed class OverlayAction : TweakAction
{
    private const string Path = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
    private const string Name = "ActiveOverlayAcPowerScheme";
    public const string BestPerformance = "ded574b5-45a0-4f42-8737-46345c09c238";

    public override string Kind => "overlay";
    public override string Describe() => "Mode d'alimentation sur secteur → « Meilleures performances »";
    public override string Current() => Reg.Str("HKLM", Path, Name) ?? "(défaut)";
    public override bool IsApplied() => string.Equals(Reg.Str("HKLM", Path, Name), BestPerformance, StringComparison.OrdinalIgnoreCase);

    public override ActionRecord Capture()
    {
        var rec = RegAction.CaptureValue("HKLM", Path, Name, Describe());
        rec.Kind = Kind;
        return rec;
    }

    public override void Apply(ApplyContext ctx)
    {
        Reg.Write("HKLM", Path, Name, RegistryValueKind.String, BestPerformance);
        Native.SetActiveOverlay(Guid.Parse(BestPerformance));
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        RegAction.Restore(r, ctx);
        var original = r.Orig("exists") == "1" && Guid.TryParse(r.Orig("data"), out var g) ? g : Guid.Empty;
        Native.SetActiveOverlay(original);
    }
}

/// <summary>Hibernation (powercfg /hibernate).</summary>
public sealed class HibernateAction : TweakAction
{
    private readonly bool _enable;
    public HibernateAction(bool enable) => _enable = enable;

    public override string Kind => "hiber";
    public override string Describe() => _enable ? "Hibernation activée" : "Hibernation désactivée (libère l'équivalent de ta RAM sur C:)";

    public static bool IsOn() =>
        (Reg.Dword("HKLM", @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled")
         ?? Reg.Dword("HKLM", @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabledDefault")
         ?? 0) == 1;
    public override string Current() => IsOn() ? "activée" : "désactivée";
    public override bool IsApplied() => IsOn() == _enable;

    public override ActionRecord Capture() => new()
    {
        Kind = Kind,
        Description = Describe(),
        P = { ["enable"] = _enable ? "1" : "0" },
        O = { ["enabled"] = IsOn() ? "1" : "0" },
    };

    public override void Apply(ApplyContext ctx) => Set(_enable);

    private static void Set(bool on)
    {
        var r = Proc.Run(Proc.Sys("powercfg.exe"), on ? "/hibernate on" : "/hibernate off", 30_000);
        if (!r.Ok) throw new InvalidOperationException($"powercfg : {r.All}");
    }

    public static void Restore(ActionRecord r, ApplyContext ctx) => Set(r.Orig("enabled") == "1");
    public static bool AtOriginal(ActionRecord r) => IsOn() == (r.Orig("enabled") == "1");
}

/// <summary>Accélération de la souris (« Améliorer la précision du pointeur »), appliquée immédiatement.</summary>
public sealed class MouseAccelAction : TweakAction
{
    private const string Path = @"Control Panel\Mouse";

    public override string Kind => "mouse";
    public override string Describe() => "Accélération de la souris désactivée (MouseSpeed = 0)";
    public override string Current() => Reg.Str("HKCU", Path, "MouseSpeed") == "0" ? "désactivée" : "activée";
    public override bool IsApplied() => Reg.Str("HKCU", Path, "MouseSpeed") == "0";

    public override ActionRecord Capture() => new()
    {
        Kind = Kind,
        Description = Describe(),
        O =
        {
            ["speed"] = Reg.Str("HKCU", Path, "MouseSpeed") ?? "1",
            ["t1"] = Reg.Str("HKCU", Path, "MouseThreshold1") ?? "6",
            ["t2"] = Reg.Str("HKCU", Path, "MouseThreshold2") ?? "10",
        },
    };

    public override void Apply(ApplyContext ctx) => Set(0, 0, 0);

    private static void Set(int t1, int t2, int speed)
    {
        if (!Native.SystemParametersInfo(Native.SPI_SETMOUSE, 0, new[] { t1, t2, speed },
                Native.SPIF_UPDATEINIFILE | Native.SPIF_SENDCHANGE))
        {
            Reg.Write("HKCU", Path, "MouseSpeed", RegistryValueKind.String, speed.ToString(CultureInfo.InvariantCulture));
            Reg.Write("HKCU", Path, "MouseThreshold1", RegistryValueKind.String, t1.ToString(CultureInfo.InvariantCulture));
            Reg.Write("HKCU", Path, "MouseThreshold2", RegistryValueKind.String, t2.ToString(CultureInfo.InvariantCulture));
        }
    }

    private static int I(string? s, int d) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : d;

    public static void Restore(ActionRecord r, ApplyContext ctx) =>
        Set(I(r.Orig("t1"), 6), I(r.Orig("t2"), 10), I(r.Orig("speed"), 1));

    public static bool AtOriginal(ActionRecord r) => Reg.Str("HKCU", Path, "MouseSpeed") == r.Orig("speed");
}

/// <summary>Élément de la configuration de démarrage (bcdedit), supprimé ou fixé.</summary>
public sealed class BcdAction : TweakAction
{
    public string Element { get; }

    /// <summary>null = suppression de l'élément.</summary>
    public string? Target { get; }

    public BcdAction(string element, string? target)
    {
        Element = element;
        Target = target;
    }

    private static readonly HashSet<string> Yes = new(StringComparer.OrdinalIgnoreCase)
    {
        "yes", "oui", "ja", "sí", "si", "sim", "sì", "tak", "да", "evet", "ano", "igen", "kyllä", "true", "on",
    };

    private static readonly HashSet<string> No = new(StringComparer.OrdinalIgnoreCase)
    {
        "no", "non", "nein", "não", "nie", "нет", "hayır", "ne", "nem", "ei", "false", "nee", "nej",
    };

    public override string Kind => "bcd";
    public override string Describe() => Target == null
        ? $"Démarrage : option « {Element} » supprimée (valeur par défaut de Windows)"
        : $"Démarrage : « {Element} » = {Target}";

    /// <summary>Valeur actuelle normalisée (yes/no/auto/off…), null si absente.</summary>
    public static string? Read(string element)
    {
        var r = Proc.Run(Proc.Sys("bcdedit.exe"), "/enum {current}", 30_000);
        if (!r.Ok) throw new InvalidOperationException($"bcdedit : {r.All}");
        foreach (var raw in r.Out.Split('\n'))
        {
            var line = raw.Trim();
            var m = Regex.Match(line, $@"^{Regex.Escape(element)}\s+(.+)$", RegexOptions.IgnoreCase);
            if (!m.Success) continue;
            var v = m.Groups[1].Value.Trim();
            if (Yes.Contains(v)) return "yes";
            if (No.Contains(v)) return "no";
            return v.ToLowerInvariant();
        }

        return null;
    }

    public override string Current() => Read(Element) ?? "(défaut)";
    public override bool IsApplied() => Target == null ? Read(Element) == null : Read(Element) == Target.ToLowerInvariant();

    public override ActionRecord Capture()
    {
        var v = Read(Element);
        return new ActionRecord
        {
            Kind = Kind,
            Description = Describe(),
            P = { ["element"] = Element, ["target"] = Target },
            O = { ["present"] = v == null ? "0" : "1", ["value"] = v },
        };
    }

    public override void Apply(ApplyContext ctx)
    {
        Set(Element, Target);
        ctx.RebootNeeded = true;
    }

    private static void Set(string element, string? value)
    {
        var args = value == null ? $"/deletevalue {{current}} {element}" : $"/set {{current}} {element} {value}";
        var r = Proc.Run(Proc.Sys("bcdedit.exe"), args, 30_000);
        if (!r.Ok && value != null) throw new InvalidOperationException($"bcdedit : {r.All}");
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        Set(r.Get("element")!, r.Orig("present") == "1" ? r.Orig("value") : null);
        ctx.RebootNeeded = true;
    }

    public static bool AtOriginal(ActionRecord r)
    {
        var v = Read(r.Get("element")!);
        return r.Orig("present") == "1" ? v == r.Orig("value") : v == null;
    }
}

/// <summary>Fichier d'échange géré automatiquement par Windows.</summary>
public sealed class PagefileAction : TweakAction
{
    private const string Path = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";

    public override string Kind => "pagefile";
    public override string Describe() => "Fichier d'échange remis en gestion automatique par Windows";

    public static bool IsAuto()
    {
        var cs = Wmi.Query(@"root\cimv2", "SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem").FirstOrDefault();
        return cs != null && Wmi.Bool(cs, "AutomaticManagedPagefile") == true;
    }

    public override string Current() => IsAuto() ? "automatique" : "manuel / désactivé";
    public override bool IsApplied() => IsAuto();

    public override ActionRecord Capture()
    {
        var files = Reg.Read("HKLM", Path, "PagingFiles");
        return new ActionRecord
        {
            Kind = Kind,
            Description = Describe(),
            O = { ["auto"] = IsAuto() ? "1" : "0", ["filesExists"] = files.Exists ? "1" : "0", ["files"] = files.Data },
        };
    }

    public override void Apply(ApplyContext ctx)
    {
        SetAuto(true);
        ctx.RebootNeeded = true;
    }

    private static void SetAuto(bool auto)
    {
        using var mc = new ManagementClass(@"root\cimv2", "Win32_ComputerSystem", null);
        foreach (ManagementObject o in mc.GetInstances())
        {
            o["AutomaticManagedPagefile"] = auto;
            o.Put();
        }
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        SetAuto(r.Orig("auto") == "1");
        if (r.Orig("filesExists") == "1" && r.Orig("files") != null)
            Reg.Write("HKLM", Path, "PagingFiles", RegistryValueKind.MultiString, r.Orig("files")!);
        ctx.RebootNeeded = true;
    }

    public static bool AtOriginal(ActionRecord r) => IsAuto() == (r.Orig("auto") == "1");
}

/// <summary>TRIM des SSD (fsutil behavior DisableDeleteNotify).</summary>
public sealed class TrimAction : TweakAction
{
    public override string Kind => "trim";
    public override string Describe() => "TRIM activé pour les SSD (NTFS DisableDeleteNotify = 0)";

    public static int? Read()
    {
        var r = Proc.Run(Proc.Sys("fsutil.exe"), "behavior query DisableDeleteNotify", 20_000);
        var m = Regex.Match(r.Out, @"NTFS\s+DisableDeleteNotify\s*=\s*(\d)", RegexOptions.IgnoreCase);
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    public override string Current() => Read() switch { 0 => "actif", 1 => "désactivé", _ => "inconnu" };
    public override bool IsApplied() => Read() != 1;

    public override ActionRecord Capture() => new()
    {
        Kind = Kind,
        Description = Describe(),
        O = { ["value"] = Read()?.ToString(CultureInfo.InvariantCulture) },
    };

    public override void Apply(ApplyContext ctx) => Set(0);

    private static void Set(int v)
    {
        var r = Proc.Run(Proc.Sys("fsutil.exe"), $"behavior set DisableDeleteNotify NTFS {v}", 20_000);
        if (!r.Ok) throw new InvalidOperationException($"fsutil : {r.All}");
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        if (int.TryParse(r.Orig("value"), out var v)) Set(v);
    }

    public static bool AtOriginal(ActionRecord r) => r.Orig("value") == null || Read()?.ToString(CultureInfo.InvariantCulture) == r.Orig("value");
}

/// <summary>Réglages TCP globaux (autotuning, RSS) lus via CIM et écrits via netsh.</summary>
public sealed class TcpGlobalAction : TweakAction
{
    public string Setting { get; }
    public string Target { get; }

    public TcpGlobalAction(string setting, string target)
    {
        Setting = setting;
        Target = target;
    }

    private static readonly string[] AutoTuning = { "disabled", "highlyrestricted", "restricted", "normal", "experimental" };

    public override string Kind => "tcp";
    public override string Describe() => $"TCP : {Setting} = {Target}";

    public static string? Read(string setting)
    {
        if (setting == "autotuninglevel")
        {
            var o = Wmi.Query(@"root\StandardCimv2", "SELECT AutoTuningLevelLocal FROM MSFT_NetTCPSetting WHERE SettingName='Internet'").FirstOrDefault();
            if (o == null) return null;
            var v = (int)Wmi.Long(o, "AutoTuningLevelLocal", -1);
            return v >= 0 && v < AutoTuning.Length ? AutoTuning[v] : null;
        }

        var g = Wmi.Query(@"root\StandardCimv2", "SELECT ReceiveSideScaling FROM MSFT_NetOffloadGlobalSetting").FirstOrDefault();
        if (g == null) return null;
        return Wmi.Long(g, "ReceiveSideScaling", -1) switch { 1 => "enabled", 0 => "disabled", _ => null };
    }

    public override string Current() => Read(Setting) ?? "inconnu";
    public override bool IsApplied() => Read(Setting) is not { } v || v == Target;

    public override ActionRecord Capture() => new()
    {
        Kind = Kind,
        Description = Describe(),
        P = { ["setting"] = Setting, ["target"] = Target },
        O = { ["value"] = Read(Setting) },
    };

    public override void Apply(ApplyContext ctx) => Set(Setting, Target);

    private static void Set(string setting, string value)
    {
        var r = Proc.Run(Proc.Sys("netsh.exe"), $"int tcp set global {setting}={value}", 30_000);
        if (!r.Ok) throw new InvalidOperationException($"netsh : {r.All}");
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        var v = r.Orig("value");
        if (!string.IsNullOrEmpty(v)) Set(r.Get("setting")!, v);
    }

    public static bool AtOriginal(ActionRecord r) => r.Orig("value") == null || Read(r.Get("setting")!) == r.Orig("value");
}

/// <summary>Action ponctuelle non réversible (nettoyage, commande de maintenance).</summary>
public sealed class FuncAction : TweakAction
{
    private readonly string _label;
    private readonly Action<ApplyContext> _run;
    private readonly Func<bool>? _isDone;

    public FuncAction(string label, Action<ApplyContext> run, Func<bool>? isDone = null)
    {
        _label = label;
        _run = run;
        _isDone = isDone;
    }

    public override string Kind => "fn";
    public override string Describe() => _label;
    public override string Current() => "";
    public override bool IsApplied() => _isDone?.Invoke() ?? false;
    public override bool Reversible => false;

    public override ActionRecord Capture() => new() { Kind = Kind, Description = _label, Reversible = false };
    public override void Apply(ApplyContext ctx) => _run(ctx);

    public static FuncAction Command(string label, string exe, string args, int timeoutMs = 600_000, params int[] okCodes) =>
        new(label, _ =>
        {
            var r = Proc.Run(exe, args, timeoutMs);
            if (r.ExitCode != 0 && !okCodes.Contains(r.ExitCode))
                throw new InvalidOperationException($"{System.IO.Path.GetFileName(exe)} {args} → code {r.ExitCode} : {Trim(r.All)}");
            Log.Info($"{label} : {Trim(r.All)}");
        });

    private static string Trim(string s) => s.Length > 400 ? s[..400] + "…" : s;
}

internal static class JsonHelp
{
    public static string Arr(IEnumerable<string> items) => JsonSerializer.Serialize(items.ToArray());
    public static string[] Parse(string? s) => string.IsNullOrEmpty(s) ? Array.Empty<string>() : JsonSerializer.Deserialize<string[]>(s) ?? Array.Empty<string>();
}
