using System.Globalization;
using TuneOptimization.Core;
using Microsoft.Win32;

namespace TuneOptimization.Tweaks;

/// <summary>Écrit ou supprime une valeur de registre.</summary>
public sealed class RegAction : TweakAction
{
    public string Hive { get; }
    public string Path { get; }
    public string Name { get; }
    public RegistryValueKind ValueKind { get; }

    /// <summary>null = suppression de la valeur.</summary>
    public string? Data { get; }

    public RegAction(string hive, string path, string name, RegistryValueKind kind, string? data)
    {
        Hive = hive;
        Path = path;
        Name = name;
        ValueKind = kind;
        Data = data;
    }

    public static RegAction Dword(string hive, string path, string name, long value) =>
        new(hive, path, name, RegistryValueKind.DWord, unchecked((uint)value).ToString(CultureInfo.InvariantCulture));

    public static RegAction String(string hive, string path, string name, string value) =>
        new(hive, path, name, RegistryValueKind.String, value);

    public static RegAction Remove(string hive, string path, string name) =>
        new(hive, path, name, RegistryValueKind.None, null);

    public override string Kind => "reg";

    public override string Describe() => Data == null
        ? $"{Hive}\\{Path} → « {Name} » supprimé"
        : $"{Hive}\\{Path} → « {Name} » = {Data}";

    public override string Current()
    {
        var v = Reg.Read(Hive, Path, Name);
        return v.Exists ? v.Data ?? "" : "(absent)";
    }

    public override bool IsApplied()
    {
        var v = Reg.Read(Hive, Path, Name);
        return Data == null ? !v.Exists : v.Exists && Same(v, Data);
    }

    private bool Same(Reg.Val v, string data)
    {
        if (v.Data != data) return false;
        bool IsText(RegistryValueKind k) => k is RegistryValueKind.String or RegistryValueKind.ExpandString;
        return v.Kind == ValueKind || (IsText(v.Kind) && IsText(ValueKind));
    }

    public override ActionRecord Capture() => CaptureValue(Hive, Path, Name, Describe());

    public static ActionRecord CaptureValue(string hive, string path, string name, string description)
    {
        var v = Reg.Read(hive, path, name);
        return new ActionRecord
        {
            Kind = "reg",
            Description = description,
            P = { ["hive"] = hive, ["path"] = path, ["name"] = name },
            O = { ["exists"] = v.Exists ? "1" : "0", ["kind"] = v.Kind.ToString(), ["data"] = v.Data },
        };
    }

    public override void Apply(ApplyContext ctx)
    {
        if (Data == null) Reg.Delete(Hive, Path, Name);
        else Reg.Write(Hive, Path, Name, ValueKind, Data);
    }

    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        var hive = r.Get("hive")!;
        var path = r.Get("path")!;
        var name = r.Get("name")!;
        if (r.Orig("exists") == "1")
            Reg.Write(hive, path, name, Enum.Parse<RegistryValueKind>(r.Orig("kind") ?? "String"), r.Orig("data") ?? "");
        else
            Reg.Delete(hive, path, name);
    }

    public static bool AtOriginal(ActionRecord r)
    {
        var v = Reg.Read(r.Get("hive")!, r.Get("path")!, r.Get("name")!);
        return r.Orig("exists") == "1" ? v.Exists && v.Data == r.Orig("data") : !v.Exists;
    }
}

/// <summary>
/// Modifie une entrée « clé=valeur; » dans HKCU\…\DirectX\UserGpuPreferences\DirectXUserGlobalSettings
/// (optimisations des jeux fenêtrés, VRR) sans écraser les autres réglages.
/// </summary>
public sealed class DirectXSettingAction : TweakAction
{
    private const string Path = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string Name = "DirectXUserGlobalSettings";
    private readonly string _key;
    private readonly string _value;

    public DirectXSettingAction(string key, string value)
    {
        _key = key;
        _value = value;
    }

    public override string Kind => "reg";
    public override string Describe() => $"Réglage graphique Windows « {_key} » = {_value}";
    public override string Current() => Read().TryGetValue(_key, out var v) ? v : "(défaut)";
    public override bool IsApplied() => Read().TryGetValue(_key, out var v) && v == _value;

    private static Dictionary<string, string> Parse(string? s)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var part in (s ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2) d[kv[0].Trim()] = kv[1].Trim();
        }

        return d;
    }

    private static Dictionary<string, string> Read() => Parse(Reg.Str("HKCU", Path, Name));

    public override ActionRecord Capture() => RegAction.CaptureValue("HKCU", Path, Name, Describe());

    public override void Apply(ApplyContext ctx)
    {
        var d = Read();
        d[_key] = _value;
        Reg.Write("HKCU", Path, Name, RegistryValueKind.String, string.Concat(d.Select(kv => $"{kv.Key}={kv.Value};")));
    }
}

/// <summary>Ajoute un drapeau de compatibilité (ex. désactiver les optimisations plein écran) à un .exe.</summary>
public sealed class AppCompatFlagAction : TweakAction
{
    private const string Path = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    private readonly string _exe;
    private readonly string _flag;

    public AppCompatFlagAction(string exe, string flag)
    {
        _exe = exe;
        _flag = flag;
    }

    public override string Kind => "reg";
    public override string Describe() => $"{System.IO.Path.GetFileName(_exe)} : drapeau de compatibilité {_flag}";
    public override string Current() => Reg.Str("HKCU", Path, _exe) ?? "(aucun)";

    public override bool IsApplied() =>
        (Reg.Str("HKCU", Path, _exe) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Contains(_flag, StringComparer.OrdinalIgnoreCase);

    public override ActionRecord Capture() => RegAction.CaptureValue("HKCU", Path, _exe, Describe());

    public override void Apply(ApplyContext ctx)
    {
        var parts = (Reg.Str("HKCU", Path, _exe) ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!parts.Contains("~")) parts.Insert(0, "~");
        if (!parts.Contains(_flag, StringComparer.OrdinalIgnoreCase)) parts.Add(_flag);
        Reg.Write("HKCU", Path, _exe, RegistryValueKind.String, string.Join(" ", parts));
    }
}
