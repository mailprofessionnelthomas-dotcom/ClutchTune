using TuneOptimization.Core;
using Microsoft.Win32;

namespace TuneOptimization.Tweaks;

/// <summary>Lecture des réglages avancés d'une carte réseau (clé de classe du pilote, indépendante de la langue).</summary>
public static class NicHelper
{
    public static string ParamsKey(string classKey, string keyword) => $@"{classKey}\Ndi\params\{keyword}";

    public static bool HasParam(string classKey, string keyword) =>
        classKey.Length > 0 && Reg.KeyExists("HKLM", ParamsKey(classKey, keyword));

    /// <summary>Valeurs autorisées (valeur brute → libellé).</summary>
    public static Dictionary<string, string> EnumValues(string classKey, string keyword)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var key = ParamsKey(classKey, keyword) + @"\enum";
        foreach (var name in Reg.ValueNames("HKLM", key))
            d[name] = Reg.Str("HKLM", key, name) ?? name;
        return d;
    }

    public static string? CurrentRaw(string classKey, string keyword) =>
        Reg.Str("HKLM", classKey, keyword) ?? Reg.Str("HKLM", ParamsKey(classKey, keyword), "default");

    public static string Label(string classKey, string keyword)
    {
        var d = Reg.Str("HKLM", ParamsKey(classKey, keyword), "ParamDesc");
        return string.IsNullOrWhiteSpace(d) || d.StartsWith('@') ? keyword : d;
    }

    public static (int Min, int Max)? IntRange(string classKey, string keyword)
    {
        var key = ParamsKey(classKey, keyword);
        var type = Reg.Str("HKLM", key, "type");
        if (type == null || !type.Contains("int", StringComparison.OrdinalIgnoreCase)) return null;
        return int.TryParse(Reg.Str("HKLM", key, "min"), out var min) && int.TryParse(Reg.Str("HKLM", key, "max"), out var max)
            ? (min, max)
            : null;
    }
}

/// <summary>Réglage avancé d'une carte réseau (EEE, Green Ethernet, modération des interruptions…).</summary>
public sealed class NicPropAction : TweakAction
{
    public string Adapter { get; }
    public string ClassKey { get; }
    public string Keyword { get; }
    public string Value { get; }
    public bool IsDword { get; init; }

    public NicPropAction(string adapter, string classKey, string keyword, string value)
    {
        Adapter = adapter;
        ClassKey = classKey;
        Keyword = keyword;
        Value = value;
    }

    public override string Kind => "nic";

    private string ValueLabel()
    {
        if (Keyword == "PnPCapabilities") return "Windows ne peut plus éteindre la carte pour économiser l'énergie";
        var values = NicHelper.EnumValues(ClassKey, Keyword);
        return values.TryGetValue(Value, out var l) && !l.StartsWith('@') ? $"{l} ({Value})" : Value;
    }

    public override string Describe() =>
        Keyword == "PnPCapabilities"
            ? $"{Adapter} : {ValueLabel()}"
            : $"{Adapter} : « {NicHelper.Label(ClassKey, Keyword)} » → {ValueLabel()}";

    public override string Current() => (IsDword ? Reg.Str("HKLM", ClassKey, Keyword) : NicHelper.CurrentRaw(ClassKey, Keyword)) ?? "(défaut)";
    public override bool IsApplied() => Current() == Value;

    public override ActionRecord Capture()
    {
        var rec = RegAction.CaptureValue("HKLM", ClassKey, Keyword, Describe());
        rec.Kind = Kind;
        rec.P["adapter"] = Adapter;
        return rec;
    }

    public override void Apply(ApplyContext ctx)
    {
        Reg.Write("HKLM", ClassKey, Keyword, IsDword ? RegistryValueKind.DWord : RegistryValueKind.String, Value);
        ctx.AdaptersToRestart.Add(Adapter);
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        RegAction.Restore(r, ctx);
        if (r.Get("adapter") is { } a) ctx.AdaptersToRestart.Add(a);
    }

    /// <summary>Redémarre une carte réseau pour appliquer ses réglages (coupure de quelques secondes).</summary>
    public static void RestartAdapter(string name)
    {
        var r = Proc.PowerShell($"Restart-NetAdapter -Name {Proc.Ps(name)} -Confirm:$false -ErrorAction Stop", 60_000);
        if (r.Ok) Log.Info($"Carte « {name} » redémarrée.");
        else Log.Warn($"Redémarrage de la carte « {name} » impossible ({r.All.Trim()}) : redémarre le PC pour appliquer.");
    }
}

/// <summary>Serveurs DNS IPv4 d'une carte (statiques ou automatiques).</summary>
public sealed class DnsAction : TweakAction
{
    public string Adapter { get; }
    public string Guid { get; }
    public string[] Servers { get; }

    public DnsAction(string adapter, string guid, string[] servers)
    {
        Adapter = adapter;
        Guid = guid;
        Servers = servers;
    }

    public override string Kind => "dns";
    public override string Describe() => $"{Adapter} : DNS = {(Servers.Length == 0 ? "automatique" : string.Join(", ", Servers))}";

    public static string[] Static(string guid) =>
        (Reg.Str("HKLM", $@"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces\{guid}", "NameServer") ?? "")
        .Split(new[] { ',', ' ' }, StringSplitOptions.RemoveEmptyEntries);

    public override string Current()
    {
        var s = Static(Guid);
        return s.Length == 0 ? "automatique (box / DHCP)" : string.Join(", ", s);
    }

    public override bool IsApplied() => Static(Guid).SequenceEqual(Servers);

    public override ActionRecord Capture() => new()
    {
        Kind = Kind,
        Description = Describe(),
        P = { ["adapter"] = Adapter, ["guid"] = Guid },
        O = { ["servers"] = string.Join(",", Static(Guid)) },
    };

    public override void Apply(ApplyContext ctx) => Set(Adapter, Servers);

    public static void Set(string adapter, string[] servers)
    {
        var netsh = Proc.Sys("netsh.exe");
        ProcResult r;
        if (servers.Length == 0)
        {
            r = Proc.Run(netsh, $"interface ipv4 set dnsservers name=\"{adapter}\" source=dhcp", 30_000);
            if (!r.Ok) throw new InvalidOperationException($"netsh : {r.All}");
        }
        else
        {
            r = Proc.Run(netsh, $"interface ipv4 set dnsservers name=\"{adapter}\" source=static address={servers[0]} register=primary validate=no", 30_000);
            if (!r.Ok) throw new InvalidOperationException($"netsh : {r.All}");
            for (int i = 1; i < servers.Length; i++)
                Proc.Run(netsh, $"interface ipv4 add dnsservers name=\"{adapter}\" address={servers[i]} index={i + 1} validate=no", 30_000);
        }

        Proc.Run(Proc.Sys("ipconfig.exe"), "/flushdns", 20_000);
    }

    public static void Restore(ActionRecord r, ApplyContext ctx) =>
        Set(r.Get("adapter")!, (r.Orig("servers") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries));

    public static bool AtOriginal(ActionRecord r) =>
        string.Join(",", Static(r.Get("guid")!)) == (r.Orig("servers") ?? "");
}

/// <summary>Stratégie QoS Windows : marque les paquets d'un jeu (utile seulement si le routeur respecte le DSCP).</summary>
public sealed class QosAction : TweakAction
{
    public string PolicyName { get; }
    public string Exe { get; }
    public int Dscp { get; }

    public QosAction(string policyName, string exe, int dscp)
    {
        PolicyName = policyName;
        Exe = exe;
        Dscp = dscp;
    }

    public override string Kind => "qos";
    public override string Describe() => $"Priorité réseau DSCP {Dscp} pour {Exe}";

    public static bool Exists(string name) =>
        Proc.PowerShell($"if (Get-NetQosPolicy -Name {Proc.Ps(name)} -ErrorAction SilentlyContinue) {{ '1' }} else {{ '0' }}", 60_000)
            .Out.Trim().EndsWith('1');

    public override string Current() => Exists(PolicyName) ? "présente" : "aucune";
    public override bool IsApplied() => Exists(PolicyName);

    public override ActionRecord Capture() => new()
    {
        Kind = Kind,
        Description = Describe(),
        P = { ["name"] = PolicyName },
        O = { ["existed"] = Exists(PolicyName) ? "1" : "0" },
    };

    public override void Apply(ApplyContext ctx)
    {
        var r = Proc.PowerShell(
            $"New-NetQosPolicy -Name {Proc.Ps(PolicyName)} -AppPathNameMatchCondition {Proc.Ps(Exe)} -DSCPAction {Dscp} " +
            "-IPProtocolMatchCondition Both -NetworkProfile All -ErrorAction Stop | Out-Null", 60_000);
        if (!r.Ok) throw new InvalidOperationException($"New-NetQosPolicy : {r.All}");
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        if (r.Orig("existed") == "1") return;
        Proc.PowerShell($"Remove-NetQosPolicy -Name {Proc.Ps(r.Get("name")!)} -Confirm:$false -ErrorAction SilentlyContinue", 60_000);
    }

    public static bool AtOriginal(ActionRecord r) => Exists(r.Get("name")!) == (r.Orig("existed") == "1");
}

/// <summary>Configuration automatique Wi-Fi (scan en arrière-plan) via l'API WLAN.</summary>
public sealed class WlanAutoConfigAction : TweakAction
{
    public string Adapter { get; }
    public Guid Interface { get; }
    public bool Enable { get; }

    public WlanAutoConfigAction(string adapter, Guid iface, bool enable)
    {
        Adapter = adapter;
        Interface = iface;
        Enable = enable;
    }

    public override string Kind => "wlan";
    public override string Describe() => $"{Adapter} : configuration automatique Wi-Fi {(Enable ? "activée" : "désactivée (plus de scan en fond, plus de reconnexion auto)")}";
    public override string Current() => Native.GetWlanAutoConfig(Interface) switch { true => "activée", false => "désactivée", null => "inconnue" };
    public override bool IsApplied() => Native.GetWlanAutoConfig(Interface) == Enable;

    public override ActionRecord Capture() => new()
    {
        Kind = Kind,
        Description = Describe(),
        P = { ["guid"] = Interface.ToString(), ["adapter"] = Adapter },
        O = { ["enabled"] = Native.GetWlanAutoConfig(Interface) == false ? "0" : "1" },
    };

    public override void Apply(ApplyContext ctx)
    {
        if (!Native.SetWlanAutoConfig(Interface, Enable)) throw new InvalidOperationException("API WLAN : réglage refusé");
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        if (!Native.SetWlanAutoConfig(System.Guid.Parse(r.Get("guid")!), r.Orig("enabled") == "1"))
            throw new InvalidOperationException("API WLAN : réglage refusé");
    }

    public static bool AtOriginal(ActionRecord r) =>
        Native.GetWlanAutoConfig(System.Guid.Parse(r.Get("guid")!)) == (r.Orig("enabled") == "1");
}
