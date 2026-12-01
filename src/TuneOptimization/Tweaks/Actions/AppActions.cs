using System.Text;
using TuneOptimization.Core;
using TuneOptimization.Detection;
using Microsoft.Win32;

namespace TuneOptimization.Tweaks;

/// <summary>Cache des applis Store installées (une seule requête PowerShell pour tout l'aperçu).</summary>
public static class AppxCache
{
    private static readonly object Gate = new();
    private static HashSet<string>? _installed;

    public static void Refresh()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var r = Proc.PowerShell("Get-AppxPackage | ForEach-Object { $_.Name }", 90_000);
        foreach (var line in r.Out.Split('\n'))
        {
            var n = line.Trim();
            if (n.Length > 0) set.Add(n);
        }

        lock (Gate) _installed = set;
    }

    public static void Seed(IEnumerable<string> names)
    {
        lock (Gate) _installed = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
    }

    public static bool Installed(string name)
    {
        lock (Gate)
        {
            if (_installed != null) return _installed.Contains(name);
        }

        Refresh();
        lock (Gate) return _installed!.Contains(name);
    }

    public static bool InstalledFresh(string name)
    {
        var r = Proc.PowerShell($"if (Get-AppxPackage -Name {Proc.Ps(name)}) {{ '1' }} else {{ '0' }}", 60_000);
        var installed = r.Out.Trim().EndsWith('1');
        lock (Gate)
        {
            if (_installed != null)
            {
                if (installed) _installed.Add(name);
                else _installed.Remove(name);
            }
        }

        return installed;
    }
}

internal static class Winget
{
    public static string Path => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps\winget.exe");

    public static bool Available => File.Exists(Path);

    public static ProcResult Run(string args, int timeoutMs = 900_000) =>
        Proc.Run(Path, args + " --accept-source-agreements --disable-interactivity", timeoutMs, new UTF8Encoding(false));
}

/// <summary>Désinstalle une appli préinstallée. Annulation = réinstallation depuis le Microsoft Store (winget).</summary>
public sealed class AppxAction : TweakAction
{
    public string Package { get; }
    public string Display { get; }
    public string? StoreId { get; }

    public AppxAction(string package, string display, string? storeId)
    {
        Package = package;
        Display = display;
        StoreId = storeId;
    }

    public override string Kind => "appx";
    public override string Describe() => $"Désinstaller « {Display} » ({Package})";
    public override string Current() => AppxCache.Installed(Package) ? "installée" : "absente";
    public override bool IsApplied() => !AppxCache.Installed(Package);

    public override ActionRecord Capture() => new()
    {
        Kind = Kind,
        Description = Describe(),
        P = { ["package"] = Package, ["display"] = Display, ["storeId"] = StoreId },
        O = { ["installed"] = AppxCache.InstalledFresh(Package) ? "1" : "0" },
    };

    public override void Apply(ApplyContext ctx)
    {
        var r = Proc.PowerShell($"Get-AppxPackage -Name {Proc.Ps(Package)} | Remove-AppxPackage -ErrorAction Stop", 300_000);
        if (AppxCache.InstalledFresh(Package))
            throw new InvalidOperationException($"Windows a refusé la désinstallation : {r.All.Trim()}");
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        var package = r.Get("package")!;
        if (r.Orig("installed") != "1" || AppxCache.InstalledFresh(package)) return;
        var storeId = r.Get("storeId");
        if (string.IsNullOrEmpty(storeId))
            throw new InvalidOperationException($"Réinstalle « {r.Get("display")} » depuis le Microsoft Store.");

        if (Winget.Available)
        {
            var w = Winget.Run($"install --id {storeId} --source msstore --exact --silent --accept-package-agreements");
            if (AppxCache.InstalledFresh(package)) return;
            Log.Warn($"winget n'a pas pu réinstaller {package} : {w.All.Trim()}");
        }

        Proc.Open($"ms-windows-store://pdp/?ProductId={storeId}");
        throw new InvalidOperationException($"Réinstallation automatique impossible : la page Store de « {r.Get("display")} » a été ouverte.");
    }

    public static bool AtOriginal(ActionRecord r) =>
        AppxCache.InstalledFresh(r.Get("package")!) == (r.Orig("installed") == "1");
}

/// <summary>Retire des applis de l'image Windows (futurs comptes). Non réversible automatiquement.</summary>
public sealed class AppxProvisionedAction : TweakAction
{
    private readonly string[] _packages;
    public AppxProvisionedAction(IEnumerable<string> packages) => _packages = packages.ToArray();

    public override string Kind => "appxprov";
    public override string Describe() => $"Retirer de l'image Windows (futurs comptes) : {string.Join(", ", _packages)}";
    public override bool IsApplied() => false;
    public override bool Reversible => false;
    public override ActionRecord Capture() => new() { Kind = Kind, Description = Describe(), Reversible = false };

    public override void Apply(ApplyContext ctx)
    {
        var list = string.Join(",", _packages.Select(Proc.Ps));
        var r = Proc.PowerShell(
            $"$names=@({list}); Get-AppxProvisionedPackage -Online | Where-Object {{ $names -contains $_.DisplayName }} | " +
            "ForEach-Object { Remove-AppxProvisionedPackage -Online -PackageName $_.PackageName -ErrorAction Continue | Out-Null; $_.DisplayName }",
            600_000);
        Log.Info($"Paquets retirés de l'image : {r.Out.Replace(Environment.NewLine, ", ").Trim(' ', ',')}");
    }
}

/// <summary>Désinstallation d'un programme classique via winget (ex. OneDrive), réinstallable via winget.</summary>
public sealed class WingetUninstallAction : TweakAction
{
    public string Id { get; }
    public string Display { get; }

    public WingetUninstallAction(string id, string display)
    {
        Id = id;
        Display = display;
    }

    public override string Kind => "winget";
    public override string Describe() => $"Désinstaller « {Display} » (winget {Id})";

    public static bool Installed(string id) => Winget.Available && Winget.Run($"list --id {id} --exact", 120_000).Ok;

    public override string Current() => Installed(Id) ? "installé" : "absent";
    public override bool IsApplied() => !Installed(Id);

    public override ActionRecord Capture() => new()
    {
        Kind = Kind,
        Description = Describe(),
        P = { ["id"] = Id, ["display"] = Display },
        O = { ["installed"] = Installed(Id) ? "1" : "0" },
    };

    public override void Apply(ApplyContext ctx)
    {
        var r = Winget.Run($"uninstall --id {Id} --exact --silent");
        if (Installed(Id)) throw new InvalidOperationException($"winget : {r.All.Trim()}");
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        var id = r.Get("id")!;
        if (r.Orig("installed") != "1" || Installed(id)) return;
        var w = Winget.Run($"install --id {id} --exact --silent --accept-package-agreements");
        if (!Installed(id)) throw new InvalidOperationException($"winget : {w.All.Trim()}");
    }

    public static bool AtOriginal(ActionRecord r) => Installed(r.Get("id")!) == (r.Orig("installed") == "1");
}

/// <summary>Désactive un programme au démarrage comme le Gestionnaire des tâches (clé StartupApproved).</summary>
public sealed class StartupAction : TweakAction
{
    public StartupEntry Entry { get; }
    public StartupAction(StartupEntry entry) => Entry = entry;

    public override string Kind => "reg";
    public override string Describe() => $"Démarrage : « {Entry.Name} » désactivé";
    public override string Current() => StartupScanner.IsEnabled(Entry.Location, Entry.Name) ? "activé" : "désactivé";
    public override bool IsApplied() => !StartupScanner.IsEnabled(Entry.Location, Entry.Name);

    public override ActionRecord Capture()
    {
        var (hive, path) = StartupScanner.ApprovedKey(Entry.Location);
        return RegAction.CaptureValue(hive, path, Entry.Name, Describe());
    }

    public override void Apply(ApplyContext ctx)
    {
        var (hive, path) = StartupScanner.ApprovedKey(Entry.Location);
        var bytes = new byte[12];
        bytes[0] = 0x03;
        BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(bytes, 4);
        Reg.Write(hive, path, Entry.Name, RegistryValueKind.Binary, Convert.ToBase64String(bytes));
    }
}
