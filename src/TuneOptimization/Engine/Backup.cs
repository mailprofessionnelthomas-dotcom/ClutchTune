using System.Management;
using System.Text.Encodings.Web;
using System.Text.Json;
using TuneOptimization.Core;
using TuneOptimization.Tweaks;
using Microsoft.Win32;

namespace TuneOptimization.Engine;

/// <summary>Une séance d'optimisation : tout ce qui a été modifié, avec l'état d'origine de chaque élément.</summary>
public sealed class BackupSession
{
    public string Id { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string Machine { get; set; } = "";
    public string Windows { get; set; } = "";
    public string AppVersion { get; set; } = "";
    public string Profile { get; set; } = "";
    public bool RestorePoint { get; set; }
    public string RestorePointNote { get; set; } = "";
    public List<BackupEntry> Entries { get; set; } = new();
}

public sealed class BackupEntry
{
    public string TweakId { get; set; } = "";
    public string Title { get; set; } = "";
    public string Category { get; set; } = "";
    public DateTime AppliedAt { get; set; }
    public List<ActionRecord> Records { get; set; } = new();

    public Category? CategoryEnum => Enum.TryParse<Category>(Category, out var c) ? c : null;
}

public static class BackupStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly object Gate = new();

    public static string FileOf(BackupSession s) => Path.Combine(AppPaths.Backups, $"session-{s.Id}.json");

    public static void Save(BackupSession s)
    {
        lock (Gate)
        {
            var file = FileOf(s);
            var tmp = file + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(s, Options));
            File.Move(tmp, file, true);
        }
    }

    public static List<BackupSession> LoadAll()
    {
        var list = new List<BackupSession>();
        if (!Directory.Exists(AppPaths.Backups)) return list;
        foreach (var file in Directory.EnumerateFiles(AppPaths.Backups, "session-*.json"))
        {
            try
            {
                var s = JsonSerializer.Deserialize<BackupSession>(File.ReadAllText(file), Options);
                if (s != null) list.Add(s);
            }
            catch (Exception ex)
            {
                Log.Error($"Sauvegarde illisible : {file}", ex);
            }
        }

        return list.OrderBy(s => s.CreatedAt).ToList();
    }

    public static string NewId() => DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
}

/// <summary>Point de restauration système (WMI SystemRestore), en contournant la limite d'un point par 24 h.</summary>
public static class RestorePoint
{
    private const string SrKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore";

    public static (bool Ok, string Message) Create(string description, Func<bool>? askEnableProtection)
    {
        var frequency = Reg.Read("HKLM", SrKey, "SystemRestorePointCreationFrequency");
        try
        {
            Reg.Write("HKLM", SrKey, "SystemRestorePointCreationFrequency", RegistryValueKind.DWord, "0");
            var code = Invoke(description);
            if (code == 0) return (true, "Point de restauration créé.");

            Log.Warn($"Point de restauration refusé (code {code}) : la protection système est peut-être désactivée.");
            if (askEnableProtection?.Invoke() == true)
            {
                Enable((Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + "\\");
                code = Invoke(description);
                if (code == 0) return (true, "Protection système activée sur le disque Windows et point de restauration créé.");
            }

            return (false, $"Point de restauration impossible (code {code}). La sauvegarde JSON de TuneOptimization reste active.");
        }
        catch (Exception ex)
        {
            return (false, $"Point de restauration impossible ({ex.Message}). La sauvegarde JSON de TuneOptimization reste active.");
        }
        finally
        {
            try
            {
                if (frequency.Exists) Reg.Write("HKLM", SrKey, "SystemRestorePointCreationFrequency", frequency.Kind, frequency.Data ?? "");
                else Reg.Delete("HKLM", SrKey, "SystemRestorePointCreationFrequency");
            }
            catch (Exception ex)
            {
                Log.Warn($"Réglage de fréquence des points de restauration non remis : {ex.Message}");
            }
        }
    }

    private static uint Invoke(string description)
    {
        using var mc = new ManagementClass(@"\\.\root\default", "SystemRestore", null);
        using var inParams = mc.GetMethodParameters("CreateRestorePoint");
        inParams["Description"] = description;
        inParams["RestorePointType"] = 12; // MODIFY_SETTINGS
        inParams["EventType"] = 100; // BEGIN_SYSTEM_CHANGE
        using var outParams = mc.InvokeMethod("CreateRestorePoint", inParams, null);
        return Convert.ToUInt32(outParams["ReturnValue"]);
    }

    private static void Enable(string drive)
    {
        using var mc = new ManagementClass(@"\\.\root\default", "SystemRestore", null);
        using var inParams = mc.GetMethodParameters("Enable");
        inParams["Drive"] = drive;
        mc.InvokeMethod("Enable", inParams, null);
    }
}
