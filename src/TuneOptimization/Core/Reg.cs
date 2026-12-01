using System.Globalization;
using System.Text.Json;
using Microsoft.Win32;

namespace TuneOptimization.Core;

/// <summary>Accès registre (vue 64 bits) avec sérialisation texte des valeurs pour les sauvegardes JSON.</summary>
public static class Reg
{
    public sealed record Val(bool Exists, RegistryValueKind Kind, string? Data);

    public static RegistryKey Base(string hive) => hive.ToUpperInvariant() switch
    {
        "HKLM" => RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64),
        "HKCU" => RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64),
        "HKU" => RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Registry64),
        "HKCR" => RegistryKey.OpenBaseKey(RegistryHive.ClassesRoot, RegistryView.Registry64),
        _ => throw new ArgumentException($"Ruche inconnue : {hive}"),
    };

    public static Val Read(string hive, string path, string name)
    {
        try
        {
            using var key = Base(hive).OpenSubKey(path, false);
            if (key == null) return new Val(false, RegistryValueKind.None, null);
            var obj = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (obj == null) return new Val(false, RegistryValueKind.None, null);
            var kind = key.GetValueKind(name);
            return new Val(true, kind, Serialize(kind, obj));
        }
        catch (Exception ex)
        {
            Log.Warn($"Lecture registre {hive}\\{path}\\{name} impossible : {ex.Message}");
            return new Val(false, RegistryValueKind.None, null);
        }
    }

    public static string Serialize(RegistryValueKind kind, object obj) => kind switch
    {
        RegistryValueKind.DWord => unchecked((uint)Convert.ToInt32(obj, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture),
        RegistryValueKind.QWord => unchecked((ulong)Convert.ToInt64(obj, CultureInfo.InvariantCulture)).ToString(CultureInfo.InvariantCulture),
        RegistryValueKind.MultiString => JsonSerializer.Serialize(obj as string[] ?? Array.Empty<string>()),
        RegistryValueKind.Binary or RegistryValueKind.None or RegistryValueKind.Unknown =>
            obj is byte[] b ? Convert.ToBase64String(b) : obj.ToString() ?? "",
        _ => obj.ToString() ?? "",
    };

    public static object Deserialize(RegistryValueKind kind, string data) => kind switch
    {
        RegistryValueKind.DWord => unchecked((int)uint.Parse(data, CultureInfo.InvariantCulture)),
        RegistryValueKind.QWord => unchecked((long)ulong.Parse(data, CultureInfo.InvariantCulture)),
        RegistryValueKind.MultiString => JsonSerializer.Deserialize<string[]>(data) ?? Array.Empty<string>(),
        RegistryValueKind.Binary or RegistryValueKind.None or RegistryValueKind.Unknown => Convert.FromBase64String(data),
        _ => data,
    };

    public static void Write(string hive, string path, string name, RegistryValueKind kind, string data)
    {
        using var key = Base(hive).CreateSubKey(path, true)
                        ?? throw new InvalidOperationException($"Clé {hive}\\{path} impossible à créer");
        var k = kind is RegistryValueKind.Unknown ? RegistryValueKind.Binary : kind;
        key.SetValue(name, Deserialize(k, data), k);
    }

    public static void Delete(string hive, string path, string name)
    {
        using var key = Base(hive).OpenSubKey(path, true);
        key?.DeleteValue(name, false);
    }

    public static bool KeyExists(string hive, string path)
    {
        try
        {
            using var key = Base(hive).OpenSubKey(path, false);
            return key != null;
        }
        catch
        {
            return false;
        }
    }

    public static int? Dword(string hive, string path, string name)
    {
        var v = Read(hive, path, name);
        if (!v.Exists || v.Data == null) return null;
        if (v.Kind == RegistryValueKind.DWord && uint.TryParse(v.Data, NumberStyles.Integer, CultureInfo.InvariantCulture, out var u))
            return unchecked((int)u);
        return int.TryParse(v.Data, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : null;
    }

    public static string? Str(string hive, string path, string name)
    {
        var v = Read(hive, path, name);
        return v.Exists ? v.Data : null;
    }

    public static string[] SubKeys(string hive, string path)
    {
        try
        {
            using var key = Base(hive).OpenSubKey(path, false);
            return key?.GetSubKeyNames() ?? Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public static string[] ValueNames(string hive, string path)
    {
        try
        {
            using var key = Base(hive).OpenSubKey(path, false);
            return key?.GetValueNames() ?? Array.Empty<string>();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
