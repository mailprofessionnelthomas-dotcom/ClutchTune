using TuneOptimization.Core;
using TuneOptimization.Detection;

namespace TuneOptimization.Tweaks;

/// <summary>
/// Catalogue déclaratif des optimisations retenues par la recherche (docs/RECHERCHE-OPTIMISATIONS.md).
/// Les ❌ (placebo, obsolètes, dangereuses) n'y figurent volontairement pas.
/// </summary>
public static partial class Catalog
{
    private const string HKLM = "HKLM";
    private const string HKCU = "HKCU";

    private static RegAction D(string hive, string path, string name, long value) => RegAction.Dword(hive, path, name, value);
    private static RegAction S(string hive, string path, string name, string value) => RegAction.String(hive, path, name, value);
    private static Applicability Yes => Applicability.Yes;
    private static Applicability No(string reason) => Applicability.No(reason);

    public static List<Tweak> Build(TweakContext ctx)
    {
        var list = new List<Tweak>();
        list.AddRange(Gaming());
        list.AddRange(Services());
        list.AddRange(Privacy());
        list.AddRange(Network());
        list.AddRange(Cleanup());
        list.AddRange(WindowsUpdate());
        list.AddRange(Security());
        list.AddRange(Repair());
        list.AddRange(Bloatware(ctx.Sys));
        list.AddRange(Startup(ctx.Sys));
        return list;
    }

    // =====================================================================================================
    // GAMING
    // =====================================================================================================
    private static IEnumerable<Tweak> Gaming()
    {
        yield return new Tweak
        {
            Id = "G1",
            Category = Category.Gaming,
            Title = "Plan d'alimentation adapté à ton PC",
            Description = "PC fixe : copie du plan « Performances optimales » (USB et PCIe sans économie d'énergie). " +
                          "Portable / Modern Standby : mode « Meilleures performances » sur secteur. " +
                          "Ryzen X3D à 2 CCD : « Utilisation normale », obligatoire pour le parking des cœurs. " +
                          "Remplace aussi un plan tiers (Hone…) ; l'ancien plan revient si tu annules.",
            Gain = "Fréquences stables et cœurs qui ne s'endorment pas : surtout les 1 % low. Un peu plus de conso au repos.",
            Level = Level.Marginal,
            Profiles = ProfileSet.GA,
            Source = "S23, S24",
            Actions = c => c.Sys.Cpu.IsX3DDualCcd
                ? new TweakAction[] { new PowerPlanAction(PlanMode.Balanced) }
                : c.Sys.IsLaptop || c.Sys.ModernStandby
                    ? new TweakAction[] { new OverlayAction() }
                    : new TweakAction[] { new PowerPlanAction(PlanMode.Ultimate) },
        };

        yield return new Tweak
        {
            Id = "G2",
            Category = Category.Gaming,
            Title = "Mode Jeu activé",
            Description = "Windows donne la priorité au jeu et bloque l'installation de pilotes et les notifications de redémarrage pendant que tu joues.",
            Gain = "Moins d'interruptions en arrière-plan pendant les parties.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[]
            {
                D(HKCU, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1),
                D(HKCU, @"Software\Microsoft\GameBar", "AllowAutoGameMode", 1),
            },
        };

        yield return new Tweak
        {
            Id = "G3",
            Category = Category.Gaming,
            Title = "Enregistrement en arrière-plan (Game DVR) désactivé",
            Description = "Coupe l'enregistrement vidéo permanent et les captures automatiques de Windows. La Game Bar reste installée.",
            Gain = "Windows indique lui-même que cette option « peut affecter les performances du jeu ».",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[]
            {
                D(HKCU, @"System\GameConfigStore", "GameDVR_Enabled", 0),
                D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", 0),
                D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled", 0),
            },
        };

        yield return new Tweak
        {
            Id = "G4",
            Category = Category.Gaming,
            Title = "Optimisations pour les jeux fenêtrés",
            Description = "Passe les jeux DirectX 10/11 en fenêtré ou sans bordure au « flip model » (doc Microsoft).",
            Gain = "Moins de latence en fenêtré / plein écran fenêtré.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Source = "S9",
            When = c => c.Sys.Windows.Build >= 22621 ? Yes : No("Réglage disponible à partir de Windows 11 22H2."),
            Actions = _ => new TweakAction[] { new DirectXSettingAction("SwapEffectUpgradeEnable", "1") },
        };

        yield return new Tweak
        {
            Id = "G5",
            Category = Category.Gaming,
            Title = "Planification GPU à accélération matérielle (HAGS)",
            Description = "Activée seulement si ta carte et son pilote la gèrent. Obligatoire pour la génération d'images DLSS.",
            Gain = "Neutre à léger gain selon les jeux ; indispensable pour la frame generation.",
            Level = Level.Marginal,
            Profiles = ProfileSet.GA,
            NeedsReboot = true,
            Source = "S13, S25",
            When = c => c.Sys.HagsSupported switch
            {
                true => Yes,
                false => No("Ta carte graphique (ou son pilote) ne gère pas HAGS."),
                null => No("Le pilote ne dit pas s'il gère HAGS : on n'y touche pas."),
            },
            Actions = _ => new TweakAction[] { D(HKLM, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2) },
        };

        yield return new Tweak
        {
            Id = "G6",
            Category = Category.Gaming,
            Title = "Jeux forcés sur le GPU dédié",
            Description = "Sur un PC avec puce graphique intégrée + carte dédiée (portables surtout), chaque jeu trouvé est forcé sur la carte dédiée.",
            Gain = "Évite qu'un jeu tourne sur la puce intégrée : énorme écart de FPS.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            When = c => !c.Sys.HasIntegratedAndDedicated
                ? No("Un seul GPU actif : rien à choisir.")
                : c.Sys.Software.Games.Any(g => g.Exe != null) ? Yes : No("Aucun jeu avec exécutable connu trouvé."),
            Actions = c => c.Sys.Software.Games.Where(g => g.Exe != null)
                .Select(g => (TweakAction)S(HKCU, @"Software\Microsoft\DirectX\UserGpuPreferences", g.Exe!, "GpuPreference=2;"))
                .ToList(),
        };

        yield return new Tweak
        {
            Id = "G7",
            Category = Category.Gaming,
            Title = "Accélération de la souris désactivée",
            Description = "« Améliorer la précision du pointeur » coupé : mouvement identique quelle que soit la vitesse.",
            Gain = "Cohérence au bureau et dans les jeux sans entrée brute. CS2 utilise l'entrée brute : aucun effet dans CS2.",
            Level = Level.Marginal,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[] { new MouseAccelAction() },
        };

        yield return new Tweak
        {
            Id = "G8",
            Category = Category.Gaming,
            Title = "Raccourcis touches rémanentes / filtres / bascule désactivés",
            Description = "Plus de fenêtre qui te sort du jeu quand tu spammes Shift ou que tu gardes une touche enfoncée.",
            Gain = "Confort : plus d'alt-tab forcé en pleine partie.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[]
            {
                S(HKCU, @"Control Panel\Accessibility\StickyKeys", "Flags", "506"),
                S(HKCU, @"Control Panel\Accessibility\ToggleKeys", "Flags", "58"),
                S(HKCU, @"Control Panel\Accessibility\Keyboard Response", "Flags", "122"),
            },
        };

        yield return new Tweak
        {
            Id = "G12",
            Category = Category.Gaming,
            Title = "Effets visuels réduits (transparence, animations)",
            Description = "Transparence et animations de la barre des tâches/fenêtres coupées.",
            Gain = "Bureau plus réactif sur les petites configs. Aucun FPS en plus en plein écran.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            Actions = _ => new TweakAction[]
            {
                D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0),
                D(HKCU, @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0),
                S(HKCU, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0"),
            },
        };

        yield return new Tweak
        {
            Id = "G13",
            Category = Category.Gaming,
            Title = "Applis du Store bloquées en arrière-plan",
            Description = "Les applis du Microsoft Store ne tournent plus quand elles sont fermées.",
            Gain = "Un peu de RAM. Revers : certaines notifications (Mobile connecté, Teams) n'arrivent plus.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            Actions = _ => new TweakAction[] { D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsRunInBackground", 2) },
        };

        yield return new Tweak
        {
            Id = "G14",
            Category = Category.Gaming,
            Title = "Bridage d'énergie (Power Throttling) désactivé",
            Description = "Windows ne bride plus un programme passé en arrière-plan ou minimisé.",
            Gain = "Utile si tu alt-tab souvent. Sur PC fixe uniquement (conso un peu plus haute).",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = c => c.Sys.IsLaptop ? No("Portable : on garde la gestion d'énergie de Windows.") : Yes,
            Actions = _ => new TweakAction[] { D(HKLM, @"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1) },
        };

        yield return new Tweak
        {
            Id = "G15",
            Category = Category.Gaming,
            Title = "Démarrage rapide désactivé",
            Description = "« Arrêter » fait un vrai arrêt : pilotes et services repartent de zéro à chaque démarrage.",
            Gain = "Moins de bugs de pilotes après un arrêt. Démarrage un poil plus lent.",
            Level = Level.Marginal,
            Profiles = ProfileSet.GA,
            Actions = _ => new TweakAction[] { D(HKLM, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0) },
        };

        yield return new Tweak
        {
            Id = "G16",
            Category = Category.Gaming,
            Title = "Hibernation désactivée",
            Description = "Supprime le fichier hiberfil.sys (environ la taille de ta RAM sur C:).",
            Gain = "Espace disque. Aucun effet sur les FPS.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = c => c.Sys.IsLaptop
                ? No("Portable : l'hibernation protège ta session quand la batterie est vide.")
                : HibernateAction.IsOn() ? Yes : No("Hibernation déjà désactivée (ou non gérée par ce PC)."),
            Actions = _ => new TweakAction[] { new HibernateAction(false) },
        };

        yield return new Tweak
        {
            Id = "G17",
            Category = Category.Gaming,
            Title = "Optimisations plein écran (FSO) désactivées pour tes jeux",
            Description = "Drapeau de compatibilité par jeu (comme la case « Désactiver les optimisations plein écran »).",
            Gain = "Variable selon les jeux : parfois mieux, parfois pire. À tester avec la mesure FPS.",
            Level = Level.Marginal,
            Profiles = ProfileSet.None,
            When = c => c.Sys.Software.Games.Any(g => g.Exe != null) ? Yes : No("Aucun jeu avec exécutable connu trouvé."),
            Actions = c => c.Sys.Software.Games.Where(g => g.Exe != null)
                .Select(g => (TweakAction)new AppCompatFlagAction(g.Exe!, "DISABLEDXMAXIMIZEDWINDOWEDMODE"))
                .ToList(),
        };

        yield return new Tweak
        {
            Id = "G18",
            Category = Category.Gaming,
            Title = "Taux de rafraîchissement variable pour les jeux sans VRR",
            Description = "Option Windows qui étend FreeSync/G-Sync aux jeux DirectX 11 qui ne le gèrent pas eux-mêmes.",
            Gain = "Utile seulement avec un écran FreeSync / G-Sync.",
            Level = Level.Marginal,
            Profiles = ProfileSet.None,
            When = c => c.Sys.Windows.Build >= 22621 ? Yes : No("Réglage disponible à partir de Windows 11 22H2."),
            Actions = _ => new TweakAction[] { new DirectXSettingAction("VRROptimizeEnable", "1") },
        };

        yield return new Tweak
        {
            Id = "M1",
            Category = Category.Gaming,
            Title = "Désactiver MPO (seulement contre un scintillement)",
            Description = "Clé OverlayTestMode = 5 (méthode NVIDIA). Uniquement si tu as des scintillements ou écrans noirs en fenêtré.",
            Gain = "Répare certains scintillements. Peut AUGMENTER la latence en fenêtré, et la clé n'est pas documentée (peut ne plus marcher en 24H2+).",
            Level = Level.Risky,
            Profiles = ProfileSet.None,
            NeedsReboot = true,
            Warning = "À ne cocher que si tu as un problème d'affichage. Ce n'est PAS un gain de FPS.",
            Source = "S10",
            Actions = _ => new TweakAction[] { D(HKLM, @"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5) },
        };
    }
}
