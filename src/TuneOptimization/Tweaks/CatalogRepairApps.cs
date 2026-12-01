using System.Globalization;
using System.Text.RegularExpressions;
using TuneOptimization.Core;
using TuneOptimization.Detection;

namespace TuneOptimization.Tweaks;

public static partial class Catalog
{
    // =====================================================================================================
    // RÉPARER LES ANCIENS TWEAKS (Hone, Atlas, WinUtil, scripts…)
    // =====================================================================================================
    private static readonly (string Service, StartMode Default, Func<TweakContext, bool> Wanted, string Why)[] UsefulServices =
    {
        ("WSearch", StartMode.AutoDelayed, _ => true, "recherche Windows (menu Démarrer, Explorateur)"),
        ("XboxGipSvc", StartMode.Manual, c => c.Sys.Peripherals.HasXboxController || !c.Choices.NoXbox, "manettes et accessoires Xbox"),
        ("XblAuthManager", StartMode.Manual, c => !c.Choices.NoXbox, "connexion Xbox / Game Pass"),
        ("XblGameSave", StartMode.Manual, c => !c.Choices.NoXbox, "sauvegardes Xbox"),
        ("XboxNetApiSvc", StartMode.Manual, c => !c.Choices.NoXbox, "réseau Xbox Live"),
        ("wuauserv", StartMode.Manual, _ => true, "Windows Update"),
        ("UsoSvc", StartMode.AutoDelayed, _ => true, "orchestrateur de mises à jour"),
        ("BITS", StartMode.Manual, _ => true, "téléchargements en arrière-plan (mises à jour, Store)"),
        ("DoSvc", StartMode.AutoDelayed, _ => true, "téléchargement des mises à jour"),
        ("AppXSvc", StartMode.Manual, _ => true, "installation des applis du Store"),
        ("ClipSVC", StartMode.Manual, _ => true, "licences des applis du Store"),
        ("InstallService", StartMode.Manual, _ => true, "Microsoft Store"),
        ("Spooler", StartMode.Auto, c => c.Sys.Peripherals.HasPhysicalPrinter, "impression (imprimante détectée)"),
        ("TextInputManagementService", StartMode.Auto, _ => true, "saisie de texte, emojis, clavier tactile"),
        ("Audiosrv", StartMode.Auto, _ => true, "son"),
        ("AudioEndpointBuilder", StartMode.Auto, _ => true, "son"),
        ("Dnscache", StartMode.Auto, _ => true, "résolution DNS"),
        ("Dhcp", StartMode.Auto, _ => true, "adresse IP automatique"),
        ("NlaSvc", StartMode.Auto, _ => true, "détection du réseau"),
        ("nsi", StartMode.Auto, _ => true, "réseau de base"),
        ("WlanSvc", StartMode.Auto, c => c.Sys.Adapters.Any(a => a.IsWifi), "Wi-Fi"),
        ("bthserv", StartMode.Manual, c => c.Sys.Peripherals.HasBluetoothRadio && !c.Choices.NoBluetooth, "Bluetooth"),
        ("BTAGService", StartMode.Manual, c => c.Sys.Peripherals.HasBluetoothRadio && !c.Choices.NoBluetooth, "audio Bluetooth"),
        ("mpssvc", StartMode.Auto, _ => true, "pare-feu Windows"),
        ("BFE", StartMode.Auto, _ => true, "moteur de filtrage (pare-feu)"),
        ("EventLog", StartMode.Auto, _ => true, "journaux d'événements"),
    };

    private static List<TweakAction> BrokenServices(TweakContext c)
    {
        var list = new List<TweakAction>();
        foreach (var (service, mode, wanted, _) in UsefulServices)
        {
            if (!wanted(c)) continue;
            var (exists, current) = ServiceAction.ReadState(service);
            if (!exists || current != StartMode.Disabled) continue;
            list.Add(new ServiceAction(service, mode) { AcceptStricter = false, StartAfter = true });
        }

        return list;
    }

    private static readonly (string Element, string? Bad, string? Fix)[] BcdChecks =
    {
        ("useplatformclock", null, null),
        ("useplatformtick", null, null),
        ("disabledynamictick", null, null),
        ("tscsyncpolicy", null, null),
        ("hypervisorlaunchtype", "off", "auto"),
    };

    private static List<TweakAction> BrokenBoot(TweakContext c)
    {
        var list = new List<TweakAction>();
        if (!c.Sys.IsAdmin) return list;
        foreach (var (element, bad, fix) in BcdChecks)
        {
            string? current;
            try
            {
                current = BcdAction.Read(element);
            }
            catch (Exception ex)
            {
                Log.Warn($"bcdedit illisible : {ex.Message}");
                return list;
            }

            if (current == null) continue;
            if (bad == null) list.Add(new BcdAction(element, null));
            else if (current == bad) list.Add(new BcdAction(element, fix));
        }

        return list;
    }

    private static bool PagefileBroken()
    {
        if (PagefileAction.IsAuto()) return false;
        var v = Reg.Read("HKLM", @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "PagingFiles");
        var entries = JsonHelp.Parse(v.Data).Where(e => !string.IsNullOrWhiteSpace(e)).ToList();
        if (entries.Count == 0) return true;
        foreach (var e in entries)
        {
            var parts = e.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3 && int.TryParse(parts[2], out var max) && max > 0 && max < 1024) return true;
        }

        return false;
    }

    private static List<TweakAction> PlaceboKeys(TweakContext c)
    {
        var list = new List<TweakAction>();
        const string ifaces = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";
        foreach (var sub in Reg.SubKeys(HKLM, ifaces))
        {
            var path = $@"{ifaces}\{sub}";
            foreach (var name in new[] { "TcpAckFrequency", "TCPNoDelay", "TcpDelAckTicks" })
                if (Reg.Read(HKLM, path, name).Exists) list.Add(RegAction.Remove(HKLM, path, name));
        }

        const string profile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
        if (Reg.Dword(HKLM, profile, "SystemResponsiveness") is { } sr && sr != 20) list.Add(D(HKLM, profile, "SystemResponsiveness", 20));
        if (Reg.Dword(HKLM, profile, "NetworkThrottlingIndex") is { } nti && nti != 10) list.Add(D(HKLM, profile, "NetworkThrottlingIndex", 10));

        const string games = profile + @"\Tasks\Games";
        if (Reg.Dword(HKLM, games, "GPU Priority") is { } gp && gp != 8) list.Add(D(HKLM, games, "GPU Priority", 8));
        if (Reg.Dword(HKLM, games, "Priority") is { } pr && pr != 2) list.Add(D(HKLM, games, "Priority", 2));
        if (Reg.Str(HKLM, games, "Scheduling Category") is { } sc && sc != "Medium") list.Add(S(HKLM, games, "Scheduling Category", "Medium"));
        if (Reg.Str(HKLM, games, "SFIO Priority") is { } sf && sf != "Normal") list.Add(S(HKLM, games, "SFIO Priority", "Normal"));

        const string kernel = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";
        if (Reg.Read(HKLM, kernel, "GlobalTimerResolutionRequests").Exists) list.Add(RegAction.Remove(HKLM, kernel, "GlobalTimerResolutionRequests"));

        const string prio = @"SYSTEM\CurrentControlSet\Control\PriorityControl";
        if (Reg.Dword(HKLM, prio, "Win32PrioritySeparation") is { } ps && ps != 2) list.Add(D(HKLM, prio, "Win32PrioritySeparation", 2));
        return list;
    }

    private static IEnumerable<Tweak> Repair()
    {
        yield return new Tweak
        {
            Id = "R1",
            Category = Category.Repair,
            Title = "Services utiles remis en marche",
            Description = "Un ancien optimiseur a désactivé des services dont Windows a besoin (recherche, manettes Xbox, mises à jour, Store, son, réseau, pare-feu…). Ils reviennent à leur réglage d'origine.",
            Gain = "Répare de vrais bugs : recherche qui ne marche plus, manette non reconnue, Store cassé…",
            Level = Level.Proven,
            Profiles = ProfileSet.GA,
            When = c => BrokenServices(c).Count > 0 ? Yes : No("Aucun service utile désactivé."),
            Actions = BrokenServices,
        };

        yield return new Tweak
        {
            Id = "R2",
            Category = Category.Repair,
            Title = "Options de démarrage « tweakées » remises par défaut",
            Description = "useplatformclock (force le HPET : plus de latence), useplatformtick, disabledynamictick, tscsyncpolicy, " +
                          "et hypervisorlaunchtype=off (casse VBS, dont FACEIT/Vanguard peuvent avoir besoin).",
            Gain = "Timer et hyperviseur à nouveau gérés par Windows comme prévu.",
            Level = Level.Proven,
            Profiles = ProfileSet.GA,
            NeedsReboot = true,
            When = c => !c.Sys.IsAdmin
                ? No("Lecture de la configuration de démarrage impossible sans droits admin.")
                : BrokenBoot(c).Count > 0 ? Yes : No("Configuration de démarrage d'origine."),
            NotByDefault = c => c.Sys.Security.BitLockerOn == false
                ? null
                : "BitLocker actif (ou inconnu) : garde ta clé de récupération sous la main avant de toucher au démarrage.",
            Actions = BrokenBoot,
        };

        yield return new Tweak
        {
            Id = "R3",
            Category = Category.Repair,
            Title = "Fichier d'échange réactivé",
            Description = "Le fichier d'échange a été désactivé ou réduit à presque rien : risque de crash « mémoire insuffisante » en jeu.",
            Gain = "Stabilité.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            NeedsReboot = true,
            When = _ => PagefileBroken() ? Yes : No("Fichier d'échange correct."),
            Actions = _ => new TweakAction[] { new PagefileAction() },
        };

        yield return new Tweak
        {
            Id = "R4",
            Category = Category.Repair,
            Title = "Clés « placebo » remises par défaut",
            Description = "Nagle (TcpAckFrequency/TCPNoDelay), SystemResponsiveness, NetworkThrottlingIndex, priorités MMCSS « Games », " +
                          "GlobalTimerResolutionRequests, Win32PrioritySeparation. Aucun gain prouvé ; GlobalTimerResolutionRequests peut augmenter conso et chauffe.",
            Gain = "Windows propre ; rien à perdre (ces clés n'apportent rien de mesurable).",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = c => PlaceboKeys(c).Count > 0 ? Yes : No("Aucune clé placebo trouvée."),
            Actions = PlaceboKeys,
        };
    }

    // =====================================================================================================
    // APPLIS PRÉINSTALLÉES
    // =====================================================================================================
    public sealed record AppDef(string Package, string Display, string? StoreId, bool DefaultOn, Level Level, string Note, bool Xbox = false);

    public static readonly AppDef[] Apps =
    {
        new("Clipchamp.Clipchamp", "Clipchamp", "9P1J8S7CCWWT", true, Level.Marginal, "Éditeur vidéo préinstallé."),
        new("Microsoft.BingNews", "Actualités", "9WZDNCRFHVFW", true, Level.Marginal, "Appli d'actualités."),
        new("Microsoft.BingWeather", "Météo", "9WZDNCRFJ3Q2", true, Level.Marginal, "Appli météo."),
        new("Microsoft.MicrosoftSolitaireCollection", "Solitaire", "9WZDNCRFHWD2", true, Level.Marginal, "Jeux de cartes avec pubs."),
        new("MSTeams", "Teams (perso)", "XP8BT8DW290MPQ", true, Level.Proven, "Se lance au démarrage."),
        new("MicrosoftTeams", "Teams (perso, ancienne version)", null, true, Level.Proven, "Se lance au démarrage."),
        new("Microsoft.Copilot", "Copilot", "9NHT9RB2F4HD", true, Level.Proven, "Assistant IA, peut tourner en fond."),
        new("Microsoft.MicrosoftOfficeHub", "Microsoft 365 Copilot", "9WZDNCRD29V9", true, Level.Marginal, "Lanceur Office."),
        new("Microsoft.Getstarted", "Conseils", null, true, Level.Marginal, "Astuces Windows."),
        new("Microsoft.GetHelp", "Obtenir de l'aide", "9PKDZBMV1H3T", true, Level.Marginal, "Assistance Microsoft."),
        new("Microsoft.WindowsFeedbackHub", "Hub de commentaires", "9NBLGGH4R32N", true, Level.Marginal, "Retours à Microsoft."),
        new("Microsoft.WindowsMaps", "Cartes", "9WZDNCRDTBVB", true, Level.Marginal, "Appli Cartes."),
        new("Microsoft.PowerAutomateDesktop", "Power Automate", "9NFTCH6J7FHV", true, Level.Marginal, "Automatisation (pro)."),
        new("Microsoft.Todos", "Microsoft To Do", "9NBLGGH5R558", true, Level.Marginal, "Listes de tâches."),
        new("Microsoft.Windows.DevHome", "Dev Home", null, true, Level.Marginal, "Abandonné par Microsoft."),
        new("Microsoft.BingSearch", "Bing Search", null, true, Level.Marginal, "Recherche Bing."),
        new("7EE7776C.LinkedInforWindows", "LinkedIn", "9WZDNCRFJ4Q7", true, Level.Marginal, "Réseau social pro."),
        new("MicrosoftWindows.Client.WebExperience", "Widgets", "9MSSGKG348SP", true, Level.Proven, "Processus Widgets en fond."),
        new("Microsoft.People", "Contacts", null, true, Level.Marginal, "Ancienne appli Contacts."),
        new("Microsoft.windowscommunicationsapps", "Courrier et Calendrier", null, true, Level.Marginal, "Retiré par Microsoft (remplacé par Outlook)."),
        new("Microsoft.MixedReality.Portal", "Portail de réalité mixte", null, true, Level.Marginal, "Casques WMR (abandonnés)."),
        new("Microsoft.549981C3F5F10", "Cortana", null, true, Level.Marginal, "Abandonné par Microsoft."),
        new("SpotifyAB.SpotifyMusic", "Spotify", "9NCBCSZSJRSB", false, Level.Marginal, "Tu t'en sers peut-être."),
        new("Microsoft.YourPhone", "Mobile connecté (Phone Link)", "9NMPJ99VJBWV", false, Level.Marginal, "Lien avec ton téléphone."),
        new("Microsoft.ZuneMusic", "Lecteur multimédia", "9WZDNCRFJ3PT", false, Level.Marginal, "Lecteur audio/vidéo de Windows."),
        new("Microsoft.ZuneVideo", "Films et TV", "9WZDNCRFJ3P2", false, Level.Marginal, "Lecteur vidéo."),
        new("Microsoft.MicrosoftStickyNotes", "Pense-bêtes", "9NBLGGH4QGHW", false, Level.Marginal, "Notes rapides."),
        new("Microsoft.WindowsSoundRecorder", "Enregistreur vocal", "9WZDNCRFHWKN", false, Level.Marginal, ""),
        new("Microsoft.WindowsAlarms", "Alarmes et horloge", "9WZDNCRFJ3PR", false, Level.Marginal, ""),
        new("MicrosoftCorporationII.QuickAssist", "Assistance rapide", "9P7BP5VNWKX5", false, Level.Marginal, "Utile pour se faire dépanner à distance."),
        new("Microsoft.OutlookForWindows", "Outlook (nouveau)", "9NRX63209R7B", false, Level.Marginal, "Mails."),
        new("Microsoft.GamingApp", "Xbox", "9MV0B5HZVK9Z", false, Level.Marginal, "Appli Xbox / Game Pass.", Xbox: true),
        new("Microsoft.XboxGamingOverlay", "Xbox Game Bar", "9NZKPSTSNW4P", false, Level.Marginal, "Overlay Win+G.", Xbox: true),
    };

    private static IEnumerable<Tweak> Bloatware(SystemInfo sys)
    {
        foreach (var d in Apps.Where(a => sys.Software.Appx.Contains(a.Package)))
        {
            var def = d;
            yield return new Tweak
            {
                Id = "APP:" + def.Package,
                Category = Category.Bloatware,
                Title = def.Display,
                Description = (def.Note.Length > 0 ? def.Note + " " : "") + $"Paquet {def.Package}.",
                Gain = def.Level == Level.Proven ? "Un programme de moins en fond (RAM, processus)." : "Un peu d'espace et moins d'encombrement.",
                Level = def.Level,
                Profiles = def.DefaultOn ? ProfileSet.GA : ProfileSet.None,
                Warning = def.StoreId != null
                    ? "Si tu annules, TuneOptimization la réinstalle depuis le Microsoft Store."
                    : "Si tu annules, il faudra la réinstaller à la main depuis le Microsoft Store (si elle y est encore).",
                When = c => def.Xbox && c.Sys.Cpu.IsX3DDualCcd
                    ? No("Ryzen X3D à 2 CCD : la Game Bar sert au parking des cœurs.")
                    : def.Xbox && !c.Choices.NoXbox
                        ? Applicability.Lock("Coche « Je n'utilise ni le Game Pass ni l'appli Xbox » pour débloquer.")
                        : Yes,
                Actions = _ => new TweakAction[] { new AppxAction(def.Package, def.Display, def.StoreId) },
            };
        }

        if (sys.Software.OneDriveInstalled && sys.Software.WingetAvailable)
        {
            yield return new Tweak
            {
                Id = "APP:OneDrive",
                Category = Category.Bloatware,
                Title = "OneDrive",
                Description = "Programme de synchronisation (désinstallé via winget).",
                Gain = "Un programme de moins au démarrage.",
                Level = Level.Marginal,
                Profiles = ProfileSet.None,
                Warning = "Tes fichiers déjà synchronisés restent sur le PC et dans le cloud. Annuler le réinstalle via winget.",
                Actions = _ => new TweakAction[] { new WingetUninstallAction("Microsoft.OneDrive", "OneDrive") },
            };
        }

        var provisioned = Apps.Where(a => a.DefaultOn).Select(a => a.Package).ToArray();
        yield return new Tweak
        {
            Id = "APPPROV",
            Category = Category.Bloatware,
            Title = "Retirer aussi ces applis pour les futurs comptes",
            Description = "Retire de l'image Windows les applis cochées par défaut (Clipchamp, Actualités, Météo, Solitaire, Teams, Copilot…) pour qu'elles ne s'installent pas sur un nouveau compte.",
            Gain = "Comptes futurs propres.",
            Level = Level.Risky,
            Profiles = ProfileSet.None,
            Reversible = false,
            Warning = "Pas d'annulation automatique : il faudrait réinstaller ces applis depuis le Store sur chaque compte.",
            When = c => c.Sys.IsAdmin ? Yes : No("Droits admin nécessaires."),
            Actions = _ => new TweakAction[] { new AppxProvisionedAction(provisioned) },
        };
    }

    // =====================================================================================================
    // PROGRAMMES AU DÉMARRAGE
    // =====================================================================================================
    private static IEnumerable<Tweak> Startup(SystemInfo sys)
    {
        foreach (var e in sys.Software.Startup.Where(x => x.Enabled && x.Advice != "systeme"))
        {
            var entry = e;
            yield return new Tweak
            {
                Id = $"RUN:{entry.Location}:{entry.Name}",
                Category = Category.Startup,
                Title = entry.Name,
                Description = $"{entry.AdviceText} ({StartupScanner.LocationLabel(entry.Location)} : {Shorten(entry.Command)})",
                Gain = entry.IsRecorder
                    ? "Fin de l'enregistrement vidéo en continu : charge GPU/CPU en moins."
                    : "Moins de RAM et de CPU utilisés au repos ; démarrage plus rapide.",
                Level = entry.Advice == "recommande" ? Level.Proven : Level.Marginal,
                Profiles = entry.Advice == "recommande" ? ProfileSet.GA : ProfileSet.None,
                Warning = "Le programme reste installé : tu peux toujours le lancer à la main.",
                Actions = _ => new TweakAction[] { new StartupAction(entry) },
            };
        }
    }

    private static string Shorten(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s.Length > 90 ? s[..87] + "…" : s;
    }

    /// <summary>Texte de comptage utilisé dans les journaux et l'autotest.</summary>
    public static string Summary(IEnumerable<Tweak> tweaks) =>
        string.Join(", ", tweaks.GroupBy(t => t.Category).Select(g => $"{Labels.Of(g.Key)} : {g.Count().ToString(CultureInfo.InvariantCulture)}"));
}
