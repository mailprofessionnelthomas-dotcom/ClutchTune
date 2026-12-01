using TuneOptimization.Core;

namespace TuneOptimization.Tweaks;

public static partial class Catalog
{
    private static bool ServiceExists(string name) => Reg.KeyExists(HKLM, $@"SYSTEM\CurrentControlSet\Services\{name}");

    private static List<TweakAction> Svcs(StartMode mode, IEnumerable<string> names) =>
        names.Where(ServiceExists).Select(n => (TweakAction)new ServiceAction(n, mode)).ToList();

    private static Applicability AnyService(IEnumerable<string> names) =>
        names.Any(ServiceExists) ? Yes : No("Service(s) absent(s) sur cette version de Windows.");

    // =====================================================================================================
    // SERVICES (Manuel plutôt que Désactivé, sauf télémétrie et services morts)
    // =====================================================================================================
    private static IEnumerable<Tweak> Services()
    {
        const string honest = " Sur Windows 11, la plupart de ces services ne tournent déjà pas : gain FPS ≈ 0, la mesure avant/après le montrera.";

        yield return new Tweak
        {
            Id = "SV1",
            Category = Category.Services,
            Title = "Télémétrie (DiagTrack) désactivée",
            Description = "Service « Expériences des utilisateurs connectés et télémétrie ». Désactivé, car en Manuel il est relancé tout seul." + honest,
            Gain = "Confidentialité ; un processus et quelques envois réseau en moins.",
            Level = Level.Marginal,
            Profiles = ProfileSet.All,
            When = _ => AnyService(new[] { "DiagTrack" }),
            Actions = _ => Svcs(StartMode.Disabled, new[] { "DiagTrack" }),
        };

        yield return new Tweak
        {
            Id = "SV2",
            Category = Category.Services,
            Title = "Routage des messages push WAP en Manuel",
            Description = "dmwappushservice : lié à la télémétrie et à la gestion d'entreprise." + honest,
            Gain = "Marginal.",
            Level = Level.Marginal,
            Profiles = ProfileSet.GA,
            When = _ => AnyService(new[] { "dmwappushservice" }),
            Actions = _ => Svcs(StartMode.Manual, new[] { "dmwappushservice" }),
        };

        yield return new Tweak
        {
            Id = "SV3",
            Category = Category.Services,
            Title = "Gestionnaire des cartes téléchargées en Manuel",
            Description = "MapsBroker : sert uniquement à l'appli Cartes." + honest,
            Gain = "Marginal.",
            Level = Level.Marginal,
            Profiles = ProfileSet.All,
            When = _ => AnyService(new[] { "MapsBroker" }),
            Actions = _ => Svcs(StartMode.Manual, new[] { "MapsBroker" }),
        };

        yield return new Tweak
        {
            Id = "SV4",
            Category = Category.Services,
            Title = "Démo commerciale, Fax et Windows Insider désactivés",
            Description = "RetailDemo (mode magasin), Fax, wisvc (programme Insider, gardé si tu es Insider).",
            Gain = "Marginal : services inutiles chez un particulier.",
            Level = Level.Marginal,
            Profiles = ProfileSet.All,
            When = _ => AnyService(new[] { "RetailDemo", "Fax", "wisvc" }),
            Actions = c => Svcs(StartMode.Disabled, new[] { "RetailDemo", "Fax" }
                .Concat(c.Sys.Software.IsInsider ? Array.Empty<string>() : new[] { "wisvc" })),
        };

        yield return new Tweak
        {
            Id = "SV5",
            Category = Category.Services,
            Title = "Contrôle parental en Manuel",
            Description = "WpcMonSvc : utile seulement avec un compte enfant Microsoft Family." + honest,
            Gain = "Marginal.",
            Level = Level.Marginal,
            Profiles = ProfileSet.GA,
            When = _ => AnyService(new[] { "WpcMonSvc" }),
            Actions = _ => Svcs(StartMode.Manual, new[] { "WpcMonSvc" }),
        };

        yield return new Tweak
        {
            Id = "SV6",
            Category = Category.Services,
            Title = "Géolocalisation en Manuel",
            Description = "lfsvc : démarre seulement quand une appli demande ta position (le fuseau horaire auto peut en dépendre).",
            Gain = "Marginal.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = _ => AnyService(new[] { "lfsvc" }),
            Actions = _ => Svcs(StartMode.Manual, new[] { "lfsvc" }),
        };

        yield return new Tweak
        {
            Id = "SV7",
            Category = Category.Services,
            Title = "Spouleur d'impression désactivé",
            Description = "Proposé seulement si aucune imprimante physique n'est installée. Bonus sécurité (failles « PrintNightmare »).",
            Gain = "Un service en moins. Revers : « Imprimer en PDF » ne marche plus.",
            Level = Level.Risky,
            Profiles = ProfileSet.None,
            Warning = "« Microsoft Print to PDF » ne fonctionnera plus tant que tu n'annules pas.",
            When = c => c.Sys.Peripherals.HasPhysicalPrinter
                ? No($"Imprimante physique détectée ({string.Join(", ", c.Sys.Peripherals.PhysicalPrinters)}) : on garde l'impression.")
                : AnyService(new[] { "Spooler" }),
            Actions = _ => Svcs(StartMode.Disabled, new[] { "Spooler" }),
        };

        yield return new Tweak
        {
            Id = "SV8",
            Category = Category.Services,
            Title = "Services Bluetooth en Manuel",
            Description = "bthserv, BTAGService, BthAvctpSvc, BluetoothUserService. Proposé si ton PC n'a pas de Bluetooth, ou si tu confirmes ne pas t'en servir.",
            Gain = "Marginal.",
            Level = Level.Marginal,
            Profiles = ProfileSet.GA,
            When = c => c.Sys.Peripherals.HasBluetoothRadio && !c.Choices.NoBluetooth
                ? Applicability.Lock("Bluetooth détecté : coche « Je n'utilise pas le Bluetooth » pour débloquer.")
                : AnyService(new[] { "bthserv", "BTAGService" }),
            Actions = _ => Svcs(StartMode.Manual, new[] { "bthserv", "BTAGService", "BthAvctpSvc", "BluetoothUserService" }),
        };

        yield return new Tweak
        {
            Id = "SV9",
            Category = Category.Services,
            Title = "Services Xbox en Manuel",
            Description = "XblAuthManager, XblGameSave, XboxNetApiSvc (+ XboxGipSvc si aucune manette Xbox n'est branchée). Seulement après ta confirmation." + honest,
            Gain = "Marginal.",
            Level = Level.Marginal,
            Profiles = ProfileSet.GA,
            When = c => c.Sys.Cpu.IsX3DDualCcd
                ? No("Ryzen X3D à 2 CCD : les services Xbox / la Game Bar servent au parking des cœurs.")
                : !c.Choices.NoXbox
                    ? Applicability.Lock("Coche « Je n'utilise ni le Game Pass ni l'appli Xbox » pour débloquer.")
                    : AnyService(new[] { "XblAuthManager", "XblGameSave", "XboxNetApiSvc" }),
            Actions = c => Svcs(StartMode.Manual, new[] { "XblAuthManager", "XblGameSave", "XboxNetApiSvc" }
                .Concat(c.Sys.Peripherals.HasXboxController ? Array.Empty<string>() : new[] { "XboxGipSvc" })),
        };

        yield return new Tweak
        {
            Id = "SV10",
            Category = Category.Services,
            Title = "Carte à puce et biométrie en Manuel (matériel absent)",
            Description = "SCardSvr, ScDeviceEnum, SCPolicySvc si aucun lecteur de carte à puce ; WbioSrvc si aucun capteur d'empreinte/visage.",
            Gain = "Marginal.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = c => SmartCardBio(c).Count > 0 ? Yes : No("Matériel présent ou services absents."),
            Actions = c => Svcs(StartMode.Manual, SmartCardBio(c)),
        };

        yield return new Tweak
        {
            Id = "SV11",
            Category = Category.Services,
            Title = "Registre à distance désactivé",
            Description = "RemoteRegistry : permet de modifier ton registre depuis le réseau. Inutile chez toi.",
            Gain = "Sécurité.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            When = _ => AnyService(new[] { "RemoteRegistry" }),
            Actions = _ => Svcs(StartMode.Disabled, new[] { "RemoteRegistry" }),
        };

        yield return new Tweak
        {
            Id = "SV12",
            Category = Category.Services,
            Title = "Téléphonie et paiements NFC en Manuel",
            Description = "PhoneSvc et SEMgrSvc : démarrent seulement si une appli en a besoin.",
            Gain = "Marginal.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = _ => AnyService(new[] { "PhoneSvc", "SEMgrSvc" }),
            Actions = _ => Svcs(StartMode.Manual, new[] { "PhoneSvc", "SEMgrSvc" }),
        };

        yield return new Tweak
        {
            Id = "SV13",
            Category = Category.Services,
            Title = "Services Killer Networking en Manuel",
            Description = "Services de la suite Killer (priorisation, analyse). La carte réseau elle-même continue de marcher avec son pilote.",
            Gain = "Marginal ; des utilisateurs signalent des pics de CPU/latence avec la suite Killer (à vérifier chez toi avec la mesure).",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = c => KillerServices(c).Count > 0 ? Yes : No("Aucun service Killer."),
            Actions = c => Svcs(StartMode.Manual, KillerServices(c)),
        };
    }

    private static List<string> SmartCardBio(TweakContext c)
    {
        var list = new List<string>();
        if (!c.Sys.Peripherals.HasSmartCardReader) list.AddRange(new[] { "SCardSvr", "ScDeviceEnum", "SCPolicySvc" });
        if (!c.Sys.Peripherals.HasBiometric) list.Add("WbioSrvc");
        return list.Where(ServiceExists).ToList();
    }

    private static List<string> KillerServices(TweakContext c) =>
        c.Sys.Software.ServiceDisplayNames
            .Where(kv => kv.Value.Contains("Killer", StringComparison.OrdinalIgnoreCase))
            .Select(kv => kv.Key)
            .ToList();

    // =====================================================================================================
    // TÉLÉMÉTRIE, PUBS, IA
    // =====================================================================================================
    private static readonly string[] TelemetryTasks =
    {
        @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser",
        @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser Exp",
        @"\Microsoft\Windows\Application Experience\ProgramDataUpdater",
        @"\Microsoft\Windows\Application Experience\MareBackup",
        @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator",
        @"\Microsoft\Windows\Customer Experience Improvement Program\UsbCeip",
        @"\Microsoft\Windows\Autochk\Proxy",
        @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector",
        @"\Microsoft\Windows\Feedback\Siuf\DmClient",
        @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload",
        @"\Microsoft\Windows\Windows Error Reporting\QueueReporting",
        @"\Microsoft\Windows\Maps\MapsUpdateTask",
        @"\Microsoft\Windows\Maps\MapsToastTask",
    };

    private static IEnumerable<Tweak> Privacy()
    {
        const string cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
        const string adv = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

        yield return new Tweak
        {
            Id = "T1",
            Category = Category.Privacy,
            Title = "Télémétrie au minimum autorisé",
            Description = "« Données de diagnostic requises » sur Famille/Pro (le niveau 0 n'existe qu'en Entreprise/Éducation, appliqué dans ce cas).",
            Gain = "Confidentialité ; impact FPS nul.",
            Level = Level.Marginal,
            Profiles = ProfileSet.All,
            Actions = c =>
            {
                var level = c.Sys.Windows.IsEnterpriseOrEducation ? 0 : 1;
                return new TweakAction[]
                {
                    D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", level),
                    D(HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\DataCollection", "AllowTelemetry", level),
                };
            },
        };

        yield return new Tweak
        {
            Id = "T2",
            Category = Category.Privacy,
            Title = "Tâches planifiées de télémétrie désactivées",
            Description = "Compatibility Appraiser, CEIP, collecteurs de diagnostic, retours, cartes… Seulement celles qui existent sur ta version de Windows.",
            Gain = "Évite des pics de CPU aléatoires (Compatibility Appraiser est souvent signalé).",
            Level = Level.Marginal,
            Profiles = ProfileSet.All,
            When = c => TelemetryTasks.Any(c.Sys.Software.ScheduledTasks.Contains) ? Yes : No("Aucune de ces tâches n'existe ici."),
            Actions = c => TelemetryTasks.Where(c.Sys.Software.ScheduledTasks.Contains)
                .Select(t => (TweakAction)new TaskAction(t, false)).ToList(),
        };

        yield return new Tweak
        {
            Id = "T3",
            Category = Category.Privacy,
            Title = "Identifiant publicitaire désactivé",
            Description = "Les applis ne peuvent plus te suivre avec un identifiant de pub.",
            Gain = "Confidentialité.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[]
            {
                D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\AdvertisingInfo", "DisabledByGroupPolicy", 1),
            },
        };

        yield return new Tweak
        {
            Id = "T4",
            Category = Category.Privacy,
            Title = "Pubs, suggestions et installations silencieuses coupées",
            Description = "Stoppe l'installation automatique d'applis promues, les suggestions du menu Démarrer et des Paramètres, " +
                          "les « astuces » de l'écran de verrouillage, l'écran « Terminer la configuration » et les pubs OneDrive dans l'Explorateur.",
            Gain = "Plus d'applis qui s'installent toutes seules ; Windows plus propre.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[]
            {
                D(HKCU, cdm, "SilentInstalledAppsEnabled", 0),
                D(HKCU, cdm, "SystemPaneSuggestionsEnabled", 0),
                D(HKCU, cdm, "SoftLandingEnabled", 0),
                D(HKCU, cdm, "PreInstalledAppsEnabled", 0),
                D(HKCU, cdm, "OemPreInstalledAppsEnabled", 0),
                D(HKCU, cdm, "RotatingLockScreenOverlayEnabled", 0),
                D(HKCU, cdm, "SubscribedContent-338387Enabled", 0),
                D(HKCU, cdm, "SubscribedContent-338388Enabled", 0),
                D(HKCU, cdm, "SubscribedContent-338389Enabled", 0),
                D(HKCU, cdm, "SubscribedContent-338393Enabled", 0),
                D(HKCU, cdm, "SubscribedContent-353694Enabled", 0),
                D(HKCU, cdm, "SubscribedContent-353696Enabled", 0),
                D(HKCU, cdm, "SubscribedContent-310093Enabled", 0),
                D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0),
                D(HKCU, adv, "ShowSyncProviderNotifications", 0),
                D(HKCU, adv, "Start_IrisRecommendations", 0),
                D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Privacy", "TailoredExperiencesWithDiagnosticDataEnabled", 0),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1),
            },
        };

        yield return new Tweak
        {
            Id = "T5",
            Category = Category.Privacy,
            Title = "Historique d'activité désactivé",
            Description = "Windows n'enregistre plus ni n'envoie la liste de ce que tu fais.",
            Gain = "Confidentialité.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[]
            {
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableActivityFeed", 0),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\System", "PublishUserActivities", 0),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\System", "UploadUserActivities", 0),
            },
        };

        yield return new Tweak
        {
            Id = "T6",
            Category = Category.Privacy,
            Title = "Recherche Bing/web retirée du menu Démarrer",
            Description = "La recherche Windows ne cherche plus sur internet : uniquement tes fichiers et applis.",
            Gain = "Recherche plus rapide, moins de réseau.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[]
            {
                D(HKCU, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1),
                D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0),
            },
        };

        yield return new Tweak
        {
            Id = "T7",
            Category = Category.Privacy,
            Title = "Copilot désactivé",
            Description = "Stratégie Copilot + bouton masqué. Pour désinstaller l'appli, coche-la dans « Applis préinstallées ».",
            Gain = "Confidentialité ; un processus en moins si l'appli était lancée.",
            Level = Level.Proven,
            Profiles = ProfileSet.GA,
            Actions = _ => new TweakAction[]
            {
                D(HKCU, @"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1),
                D(HKCU, adv, "ShowCopilotButton", 0),
            },
        };

        yield return new Tweak
        {
            Id = "T8",
            Category = Category.Privacy,
            Title = "Recall désactivé",
            Description = "Recall (captures d'écran analysées par l'IA) n'existe que sur les Copilot+ PC. Stratégies Microsoft AllowRecallEnablement / DisableAIDataAnalysis.",
            Gain = "Confidentialité.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Source = "S27",
            When = c => c.Sys.Peripherals.HasNpu ? Yes : No("Pas un Copilot+ PC (pas de NPU) : Recall n'existe pas ici."),
            Actions = _ => new TweakAction[]
            {
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "AllowRecallEnablement", 0),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
                D(HKCU, @"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1),
            },
        };

        yield return new Tweak
        {
            Id = "T9",
            Category = Category.Privacy,
            Title = "Widgets désactivés",
            Description = "Stratégie « Autoriser les widgets » = non. Le processus Widgets ne tourne plus en fond.",
            Gain = "RAM au repos.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[] { D(HKLM, @"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0) },
        };

        yield return new Tweak
        {
            Id = "T10",
            Category = Category.Privacy,
            Title = "Plus de demandes d'avis Windows",
            Description = "Fréquence des commentaires = jamais.",
            Gain = "Moins de pop-ups.",
            Level = Level.Marginal,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[]
            {
                D(HKCU, @"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "DoNotShowFeedbackNotifications", 1),
            },
        };

        yield return new Tweak
        {
            Id = "T11",
            Category = Category.Privacy,
            Title = "Edge ne tourne plus quand il est fermé",
            Description = "Coupe le « démarrage anticipé » et l'exécution en arrière-plan d'Edge. Edge reste installé et utilisable.",
            Gain = "RAM au repos (Edge préchargé en fond sinon).",
            Level = Level.Proven,
            Profiles = ProfileSet.GA,
            When = c => !c.Sys.Software.EdgeInstalled
                ? No("Edge absent.")
                : c.Sys.Software.EdgeIsDefaultBrowser ? No("Edge est ton navigateur par défaut : on ne le bride pas.") : Yes,
            Actions = _ => new TweakAction[]
            {
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0),
            },
        };

        yield return new Tweak
        {
            Id = "T12",
            Category = Category.Privacy,
            Title = "Localisation désactivée",
            Description = "Aucune appli n'a accès à ta position.",
            Gain = "Confidentialité. Revers : fuseau horaire auto et météo locale ne marchent plus.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            Actions = _ => new TweakAction[]
            {
                S(HKLM, @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\location", "Value", "Deny"),
            },
        };

        yield return new Tweak
        {
            Id = "T13",
            Category = Category.Privacy,
            Title = "Rapport d'erreurs Windows désactivé",
            Description = "Windows n'envoie plus les rapports de plantage à Microsoft.",
            Gain = "Confidentialité.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            Actions = _ => new TweakAction[] { D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\Windows Error Reporting", "Disabled", 1) },
        };
    }
}
