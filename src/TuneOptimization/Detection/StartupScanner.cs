using System.Text.RegularExpressions;
using TuneOptimization.Core;

namespace TuneOptimization.Detection;

/// <summary>
/// Programmes lancés au démarrage (clés Run + dossiers Démarrage). L'activation passe par les clés
/// « StartupApproved », exactement comme le Gestionnaire des tâches : c'est réversible et visible dans Windows.
/// </summary>
public static class StartupScanner
{
    public const string ApprovedBase = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved";
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly (string Pattern, string Advice, string Text, bool Recorder)[] Rules =
    {
        (@"\bmedal\b", "recommande", "Enregistre tes parties en continu : charge GPU/CPU permanente.", true),
        (@"overwolf", "recommande", "Plateforme d'overlays et d'enregistrement : tourne en fond.", true),
        (@"outplayed", "recommande", "Enregistrement automatique des parties.", true),
        (@"insights", "recommande", "Enregistrement automatique des parties.", true),
        (@"wallpaper(32|64|engine)|wallpaper engine", "recommande", "Fond d'écran animé : se met en pause en plein écran, mais tourne au bureau.", false),
        (@"roblox", "recommande", "Inutile au démarrage : Roblox se lance quand tu joues.", false),
        (@"browser.?assistant|opera.*assistant", "recommande", "Assistant de navigateur : inutile en fond.", false),
        (@"epicgameslauncher|epic games", "recommande", "Le launcher se lance quand tu joues.", false),
        (@"eadesktop|ea app|origin", "recommande", "Le launcher se lance quand tu joues.", false),
        (@"ubisoft|upc\.exe", "recommande", "Le launcher se lance quand tu joues.", false),
        (@"battle\.net", "recommande", "Le launcher se lance quand tu joues.", false),
        (@"spotify", "recommande", "Se lance très bien à la demande.", false),
        (@"ms-teams|\bteams\b", "recommande", "Teams perso : inutile au démarrage.", false),
        (@"skype", "recommande", "Inutile au démarrage.", false),
        (@"msedge.*(no-startup-window|autolaunch)", "recommande", "Edge préchargé en fond.", false),
        (@"ccleaner", "recommande", "Inutile en fond.", false),
        (@"adobe|acrotray|creative cloud", "recommande", "Services Adobe : inutiles en fond pour jouer.", false),
        (@"jusched|java update", "recommande", "Mise à jour Java : inutile en fond.", false),
        (@"itunes ?helper", "recommande", "Inutile en fond.", false),
        (@"cortana", "recommande", "Inutile.", false),
        (@"\bhone\b", "recommande", "Ancien optimiseur : il peut réappliquer ses réglages.", false),
        (@"steelseries|steelseriesgg", "neutre", "Garde-le si tu règles ta souris/ton casque avec. Coupe « Moments » si tu ne fais pas de clips.", false),
        (@"razer|synapse", "neutre", "Garde-le si tes profils de souris/clavier en dépendent.", false),
        (@"lghub|logitech|corsair|icue|asus armoury|armoury crate", "neutre", "Garde-le si tes périphériques en dépendent.", false),
        (@"discord", "neutre", "À toi de voir : pratique au démarrage, mais il peut se lancer à la demande.", false),
        (@"steam", "neutre", "À toi de voir : pratique pour les mises à jour de jeux.", false),
        (@"onedrive", "neutre", "Synchronise tes fichiers : coupe seulement si tu ne t'en sers pas.", false),
        (@"amdnoisesuppression|noise suppression", "neutre", "Suppression de bruit AMD (micro) : utile seulement si tu t'en sers.", false),
        (@"radeon|amd software|cncmd", "neutre", "Logiciel AMD : garde-le si tu utilises les réglages Adrenalin.", false),
        (@"securityhealth|windowsdefender|msascui", "systeme", "Sécurité Windows : à garder.", false),
        (@"rtkaud|realtek|nahimic|waves|dolby|dts", "systeme", "Audio : à garder.", false),
        (@"igfx|intel|synaptics|elan|bluetooth|nvidia|nvcontainer|ctfmon", "systeme", "Pilote ou composant système : à garder.", false),
    };

    public static (string Hive, string Path) ApprovedKey(string location) => location switch
    {
        "HKCU_RUN" => ("HKCU", ApprovedBase + @"\Run"),
        "HKLM_RUN" => ("HKLM", ApprovedBase + @"\Run"),
        "HKLM_RUN32" => ("HKLM", ApprovedBase + @"\Run32"),
        "USER_FOLDER" => ("HKCU", ApprovedBase + @"\StartupFolder"),
        "COMMON_FOLDER" => ("HKLM", ApprovedBase + @"\StartupFolder"),
        _ => throw new ArgumentException($"Emplacement inconnu : {location}"),
    };

    public static string LocationLabel(string location) => location switch
    {
        "HKCU_RUN" => "Registre (utilisateur)",
        "HKLM_RUN" => "Registre (tous les utilisateurs)",
        "HKLM_RUN32" => "Registre 32 bits",
        "USER_FOLDER" => "Dossier Démarrage",
        "COMMON_FOLDER" => "Dossier Démarrage commun",
        _ => location,
    };

    public static List<StartupEntry> Scan()
    {
        var list = new List<StartupEntry>();
        AddRun(list, "HKCU", @"Software\Microsoft\Windows\CurrentVersion\Run", "HKCU_RUN");
        AddRun(list, "HKLM", @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM_RUN");
        AddRun(list, "HKLM", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "HKLM_RUN32");
        AddFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.Startup), "USER_FOLDER");
        AddFolder(list, Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "COMMON_FOLDER");

        foreach (var e in list)
        {
            e.Enabled = IsEnabled(e.Location, e.Name);
            Classify(e);
        }

        return list;
    }

    private static void AddRun(List<StartupEntry> list, string hive, string path, string location)
    {
        foreach (var name in Reg.ValueNames(hive, path))
        {
            if (string.IsNullOrEmpty(name)) continue;
            list.Add(new StartupEntry { Name = name, Command = Reg.Str(hive, path, name) ?? "", Location = location });
        }
    }

    private static void AddFolder(List<StartupEntry> list, string folder, string location)
    {
        try
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return;
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                var name = Path.GetFileName(file);
                if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new StartupEntry { Name = name, Command = file, Location = location });
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Dossier Démarrage {folder} : {ex.Message}");
        }
    }

    public static bool IsEnabled(string location, string name)
    {
        var (hive, path) = ApprovedKey(location);
        var v = Reg.Read(hive, path, name);
        if (!v.Exists || v.Data == null) return true;
        try
        {
            var bytes = Convert.FromBase64String(v.Data);
            return bytes.Length == 0 || (bytes[0] & 1) == 0;
        }
        catch
        {
            return true;
        }
    }

    private static void Classify(StartupEntry e)
    {
        var text = e.Name + " " + e.Command;
        foreach (var (pattern, advice, desc, recorder) in Rules)
        {
            if (!Regex.IsMatch(text, pattern, I)) continue;
            e.Advice = advice;
            e.AdviceText = desc;
            e.IsRecorder = recorder;
            return;
        }

        e.Advice = "neutre";
        e.AdviceText = "Programme inconnu de TuneOptimization : coupe-le seulement si tu sais à quoi il sert.";
    }
}
