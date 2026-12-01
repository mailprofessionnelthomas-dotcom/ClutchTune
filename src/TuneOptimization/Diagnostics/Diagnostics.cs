using System.Globalization;
using TuneOptimization.Core;
using TuneOptimization.Detection;

namespace TuneOptimization.Diagnostics;

public enum DiagStatus { Ok, Info, Warning, Bad, NotApplicable }

public sealed class DiagItem
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public DiagStatus Status { get; set; }
    public string Detail { get; set; } = "";
    public string Advice { get; set; } = "";
    public int Penalty { get; set; }
    public string? Link { get; set; }

    public string Icon => Status switch
    {
        DiagStatus.Ok => "✔",
        DiagStatus.Info => "ℹ",
        DiagStatus.Warning => "!",
        DiagStatus.Bad => "✖",
        _ => "–",
    };
}

public sealed class BufferbloatSummary
{
    public double IdleMs { get; set; }
    public double LoadedMs { get; set; }
    public string Grade { get; set; } = "";
    public double DownloadMbps { get; set; }
}

/// <summary>Vérifications matérielles et conseils (BIOS, pilote, câble…) : rien n'est modifié ici.</summary>
public static class DiagnosticEngine
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static List<DiagItem> Run(SystemInfo s, BufferbloatSummary? bufferbloat = null)
    {
        var list = new List<DiagItem>();
        void Add(DiagItem d) => list.Add(d);

        // Contexte
        if (!s.IsAdmin)
            Add(new DiagItem { Id = "D0", Title = "Droits administrateur", Status = DiagStatus.Warning, Detail = "Lancé sans droits admin : analyse seule, aucune modification possible.", Advice = "Relance TuneOptimization avec un clic droit → « Exécuter en tant qu'administrateur »." });
        if (!s.Windows.IsWindows11)
            Add(new DiagItem { Id = "D0b", Title = "Version de Windows", Status = DiagStatus.Bad, Detail = $"{s.Windows.FriendlyName} : TuneOptimization est conçu pour Windows 11.", Advice = "Sur cette version, utilise TuneOptimization seulement pour l'analyse." });

        RamDiagnostics(s, Add);
        DisplayDiagnostics(s, Add);
        GpuDiagnostics(s, Add);
        BoardAndStorage(s, Add);
        NetworkDiagnostics(s, bufferbloat, Add);
        AntiCheatDiagnostics(s, Add);
        SoftwareDiagnostics(s, Add);
        return list;
    }

    // ---------------------------------------------------------------- RAM
    private static void RamDiagnostics(SystemInfo s, Action<DiagItem> add)
    {
        var r = s.Ram;
        var xmp = new DiagItem { Id = "D1", Title = "Profil XMP / EXPO de la RAM" };
        if (r.Modules.Count == 0)
        {
            xmp.Status = DiagStatus.Info;
            xmp.Detail = "Barrettes illisibles par Windows.";
        }
        else if (r.RatedSpeed is { } rated && rated > r.ConfiguredSpeed + 150)
        {
            xmp.Status = DiagStatus.Bad;
            xmp.Penalty = 20;
            xmp.Detail = $"Ta RAM tourne à {r.ConfiguredSpeed} MHz alors que le kit est vendu pour {rated} MHz ({r.RatedSpeedSource}). " +
                         "Le profil XMP/EXPO est désactivé : c'est souvent le plus gros gain possible sur les 1 % low (CS2 aime la bande passante mémoire).";
            xmp.Advice = BiosXmpAdvice(s) + (s.IsLaptop ? " Sur un portable, le BIOS ne le permet souvent pas." : "");
        }
        else if (r.RatedSpeed == null && ((r.Type == "DDR4" && r.ConfiguredSpeed <= 2400) || (r.Type == "DDR5" && r.ConfiguredSpeed <= 4800)))
        {
            xmp.Status = DiagStatus.Warning;
            xmp.Penalty = 6;
            xmp.Detail = $"{r.Type} à {r.ConfiguredSpeed} MHz : c'est la vitesse de secours. Si ton kit est vendu plus rapide (regarde l'étiquette ou la référence {r.Modules[0].PartNumber.Trim()}), le XMP/EXPO est coupé. (Confiance moyenne : référence non reconnue.)";
            xmp.Advice = BiosXmpAdvice(s);
        }
        else
        {
            xmp.Status = DiagStatus.Ok;
            xmp.Detail = $"{r.TotalGb:0} Go {r.Type} à {r.ConfiguredSpeed} MHz" + (r.RatedSpeed is { } rr ? $" (kit prévu pour {rr} MHz)." : ".");
        }

        add(xmp);

        var ch = new DiagItem { Id = "D2", Title = "Double canal (dual channel)" };
        switch (r.Channels)
        {
            case "single":
                ch.Status = DiagStatus.Bad;
                ch.Penalty = 15;
                ch.Detail = r.Modules.Count == 1
                    ? "Une seule barrette : la bande passante mémoire est divisée par deux."
                    : "Tes barrettes semblent sur le même canal : la bande passante mémoire est divisée par deux.";
                ch.Advice = r.Modules.Count == 1
                    ? "Ajoute une 2e barrette identique (même référence)."
                    : "Mets-les dans les slots recommandés par le manuel de la carte mère (souvent A2 + B2, les 2e et 4e en partant du CPU).";
                break;
            case "dual":
                ch.Status = DiagStatus.Ok;
                ch.Detail = $"{r.Modules.Count} barrettes sur des canaux différents.";
                break;
            default:
                ch.Status = DiagStatus.Info;
                ch.Detail = "Impossible de lire l'emplacement des barrettes.";
                break;
        }

        add(ch);
    }

    private static string BiosXmpAdvice(SystemInfo s)
    {
        var m = s.Board.Manufacturer.ToUpperInvariant();
        var amd = s.Cpu.IsAmd;
        if (m.Contains("ASUS"))
            return amd
                ? "BIOS ASUS (touche Suppr au démarrage) → Ai Tweaker → Ai Overclock Tuner → EXPO I / DOCP. Enregistre avec F10."
                : "BIOS ASUS (touche Suppr au démarrage) → Ai Tweaker → Ai Overclock Tuner → XMP I. Enregistre avec F10.";
        if (m.Contains("MICRO-STAR") || m.Contains("MSI"))
            return "BIOS MSI (Suppr) → bouton « A-XMP » / « EXPO » en haut à gauche → Profile 1. F10 pour enregistrer.";
        if (m.Contains("GIGABYTE"))
            return "BIOS Gigabyte (Suppr) → Tweaker → Extreme Memory Profile (X.M.P.) / EXPO → Profile1. F10 pour enregistrer.";
        if (m.Contains("ASROCK"))
            return "BIOS ASRock (F2/Suppr) → OC Tweaker → DRAM Configuration → Load XMP/EXPO Setting → Profile 1. F10 pour enregistrer.";
        return "Dans le BIOS, cherche « XMP », « EXPO » ou « DOCP » et choisis le profil 1, puis enregistre (souvent F10).";
    }

    // ---------------------------------------------------------------- Écrans
    private static void DisplayDiagnostics(SystemInfo s, Action<DiagItem> add)
    {
        foreach (var d in s.Displays)
        {
            var name = d.MonitorName.Length > 0 ? d.MonitorName : d.DeviceName;
            var item = new DiagItem { Id = "D3", Title = $"Fréquence de l'écran « {name} »" };
            if (d.MaxHz > d.CurrentHz + 1)
            {
                item.Status = DiagStatus.Bad;
                item.Penalty = 20;
                item.Detail = $"Réglé à {d.CurrentHz} Hz alors qu'il monte à {d.MaxHz} Hz en {d.Width}×{d.Height}. C'est le gain de fluidité le plus visible qui existe.";
                item.Advice = "Paramètres → Système → Écran → Écran avancé → Choisir une fréquence d'actualisation → la plus haute. Vérifie aussi le câble (DisplayPort ou HDMI 2.0+).";
            }
            else
            {
                item.Status = DiagStatus.Ok;
                item.Detail = $"{d.Width}×{d.Height} à {d.CurrentHz} Hz (le maximum de l'écran).";
            }

            add(item);
        }

        if (!s.IsLaptop && s.HasIntegratedAndDedicated)
        {
            var primary = s.Displays.FirstOrDefault(d => d.Primary);
            var onIgpu = primary != null && s.Gpus.Where(g => g.IsIntegrated)
                .Any(g => primary.AdapterName.Contains(g.Name, StringComparison.OrdinalIgnoreCase) ||
                          g.Name.Contains(primary.AdapterName, StringComparison.OrdinalIgnoreCase));
            add(new DiagItem
            {
                Id = "D4",
                Title = "Écran branché sur la bonne carte",
                Status = onIgpu ? DiagStatus.Bad : DiagStatus.Ok,
                Penalty = onIgpu ? 25 : 0,
                Detail = onIgpu
                    ? $"Ton écran principal est géré par la puce intégrée ({primary!.AdapterName}) : il est sûrement branché sur la carte mère au lieu de la carte graphique."
                    : "Écran principal géré par la carte graphique dédiée.",
                Advice = onIgpu ? "Branche le câble de l'écran sur les sorties de la carte graphique (à l'horizontale, en bas du boîtier), pas sur celles de la carte mère." : "",
            });
        }
    }

    // ---------------------------------------------------------------- GPU
    private static void GpuDiagnostics(SystemInfo s, Action<DiagItem> add)
    {
        var g = s.DedicatedGpu ?? s.Gpus.FirstOrDefault();
        if (g == null)
        {
            add(new DiagItem { Id = "D6", Title = "Carte graphique", Status = DiagStatus.Info, Detail = "Aucune carte graphique PCI détectée." });
            return;
        }

        // ReBAR / SAM
        var rebar = new DiagItem { Id = "D5", Title = "Resizable BAR / Smart Access Memory" };
        if (g.IsIntegrated || !g.SupportsReBar)
        {
            rebar.Status = DiagStatus.NotApplicable;
            rebar.Detail = $"Non supporté par {g.Name} ({g.Family}) : rien à faire, ce n'est pas un réglage raté.";
        }
        else if (g.ReBarActive == true)
        {
            rebar.Status = DiagStatus.Ok;
            rebar.Detail = $"Actif (fenêtre mémoire de {g.MaxBarMb} Mo).";
        }
        else if (g.ReBarActive == false)
        {
            rebar.Status = g.ReBarCritical ? DiagStatus.Bad : DiagStatus.Warning;
            rebar.Penalty = g.ReBarCritical ? 15 : 3;
            rebar.Detail = g.ReBarCritical
                ? "Désactivé : sur Intel Arc, c'est indispensable (jusqu'à −24 % de FPS et des saccades sans)."
                : "Désactivé : de 0 à quelques % selon les jeux.";
            rebar.Advice = "Dans le BIOS : Above 4G Decoding = Activé, Re-Size BAR Support = Activé (ou Auto), CSM = Désactivé (Windows doit être installé en UEFI/GPT). " +
                           "Il faut un CPU compatible (Intel 10e gén. et plus, Ryzen 3000 et plus) et un BIOS à jour.";
        }
        else
        {
            rebar.Status = DiagStatus.Info;
            rebar.Detail = "Impossible de lire la fenêtre mémoire de la carte.";
        }

        add(rebar);

        // Pilote
        var drv = new DiagItem { Id = "D6", Title = "Pilote graphique" };
        var date = g.DriverDate?.ToString("d MMMM yyyy", Fr) ?? "date inconnue";
        var age = g.DriverDate == null ? 0 : (DateTime.Now - g.DriverDate.Value).TotalDays;
        if (g.Vendor == GpuVendor.Amd && g.IsAmdLegacy)
        {
            drv.Status = age > 240 ? DiagStatus.Warning : DiagStatus.Info;
            drv.Penalty = age > 240 ? 3 : 0;
            drv.Detail = $"{g.Name} ({g.Family}) : pilote {g.DriverVersion} du {date}. AMD a passé Polaris/Vega sur une branche « legacy » : seulement des correctifs, plus d'optimisations pour les nouveaux jeux.";
            drv.Advice = "Vérifie de temps en temps la dernière version « Polaris/Vega » sur le site d'AMD.";
            drv.Link = "https://www.amd.com/fr/support/download/drivers.html";
        }
        else if (age > 120)
        {
            drv.Status = DiagStatus.Warning;
            drv.Penalty = 5;
            drv.Detail = $"Pilote {g.DriverVersion} du {date} (plus de 4 mois).";
            drv.Advice = "Les nouveaux pilotes corrigent souvent des bugs de jeux récents. Télécharge-le sur le site officiel (jamais sur un site tiers).";
            drv.Link = VendorUrl(g.Vendor);
        }
        else
        {
            drv.Status = DiagStatus.Ok;
            drv.Detail = $"Pilote {g.DriverVersion} du {date}.";
            drv.Link = VendorUrl(g.Vendor);
        }

        add(drv);

        add(new DiagItem
        {
            Id = "D7",
            Title = "Réglages conseillés dans le pilote",
            Status = DiagStatus.Info,
            Detail = DriverAdvice(g),
            Advice = "TuneOptimization ne touche jamais au pilote : ces réglages se font à la main.",
        });
    }

    private static string VendorUrl(GpuVendor v) => v switch
    {
        GpuVendor.Amd => "https://www.amd.com/fr/support/download/drivers.html",
        GpuVendor.Nvidia => "https://www.nvidia.com/fr-fr/drivers/",
        GpuVendor.Intel => "https://www.intel.fr/content/www/fr/fr/download-center/home.html",
        _ => "",
    };

    private static string DriverAdvice(GpuInfo g) => g.Vendor switch
    {
        GpuVendor.Amd when !g.SupportsAntiLag2 =>
            "Adrenalin → Jeux → Graphismes : Radeon Anti-Lag = Activé, Radeon Chill = Désactivé, Radeon Boost = Désactivé, Enhanced Sync = Désactivé, " +
            "FreeSync = Activé si ton écran le gère. Onglet Enregistrement : Instant Replay = Désactivé. " +
            $"Anti-Lag 2 dans CS2 n'existe pas pour ta carte ({g.Family}) : il demande une Radeon RDNA (RX 5000 et plus).",
        GpuVendor.Amd =>
            "Dans CS2 : Paramètres vidéo avancés → AMD Anti-Lag 2 = Activé. Adrenalin : Radeon Chill, Boost et Enhanced Sync = Désactivés, " +
            "FreeSync = Activé si ton écran le gère, Instant Replay = Désactivé.",
        GpuVendor.Nvidia =>
            "Dans le jeu : NVIDIA Reflex = Activé (+ Boost). Panneau NVIDIA → Gérer les paramètres 3D : Mode de faible latence = Activé (jeux sans Reflex), " +
            "Mode de gestion de l'alimentation = Performances maximales pour tes jeux. NVIDIA app : Instant Replay = Désactivé.",
        GpuVendor.Intel =>
            "Intel Graphics Software : Low Latency (XeLL) activé dans les jeux compatibles. Resizable BAR obligatoire sur Arc.",
        _ => "",
    };

    // ---------------------------------------------------------------- Carte mère & stockage
    private static void BoardAndStorage(SystemInfo s, Action<DiagItem> add)
    {
        if (s.Board.BiosDate is { } bd)
        {
            var old = (DateTime.Now - bd).TotalDays > 730;
            add(new DiagItem
            {
                Id = "D8",
                Title = "BIOS de la carte mère",
                Status = old ? DiagStatus.Warning : DiagStatus.Ok,
                Penalty = old ? 2 : 0,
                Detail = $"{s.Board.Manufacturer} {s.Board.Product}, BIOS {s.Board.BiosVersion} du {bd.ToString("d MMMM yyyy", Fr)}.",
                Advice = old ? "Un BIOS récent corrige sécurité, stabilité et compatibilité CPU/RAM. Page Support du fabricant de la carte mère. Ne coupe jamais le courant pendant la mise à jour." : "",
            });
        }

        var hddGames = s.Software.Games.Where(g => DiskOf(s, g.InstallDir)?.Media == "HDD").Select(g => g.Name).ToList();
        add(new DiagItem
        {
            Id = "D9",
            Title = "Jeux sur SSD",
            Status = hddGames.Count > 0 ? DiagStatus.Warning : (s.Software.Games.Count > 0 ? DiagStatus.Ok : DiagStatus.Info),
            Penalty = hddGames.Count > 0 ? 5 : 0,
            Detail = hddGames.Count > 0
                ? $"Sur un disque dur classique : {string.Join(", ", hddGames)}. Chargements longs et saccades de streaming."
                : s.Software.Games.Count > 0 ? $"{s.Software.Games.Count} jeu(x) trouvé(s), tous sur SSD." : "Aucun jeu trouvé (Steam, Epic, Riot, Roblox).",
            Advice = hddGames.Count > 0 ? "Déplace ces jeux sur ton SSD (Steam : Paramètres → Stockage → Déplacer)." : "",
        });

        try
        {
            var sysDrive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\");
            var freePct = 100.0 * sysDrive.AvailableFreeSpace / sysDrive.TotalSize;
            add(new DiagItem
            {
                Id = "D10",
                Title = "Espace libre sur le disque Windows",
                Status = freePct < 15 ? DiagStatus.Warning : DiagStatus.Ok,
                Penalty = freePct < 15 ? 5 : 0,
                Detail = $"{sysDrive.AvailableFreeSpace / 1e9:0} Go libres sur {sysDrive.TotalSize / 1e9:0} Go ({freePct:0} %).",
                Advice = freePct < 15 ? "Garde au moins 15 % de libre (mises à jour, caches de shaders). La catégorie Nettoyage peut aider." : "",
            });
        }
        catch
        {
            // disque illisible : on passe
        }
    }

    public static DiskInfo? DiskOf(SystemInfo s, string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root)) return null;
        var letter = char.ToUpperInvariant(root[0]);
        return s.Disks.FirstOrDefault(d => d.Letters.Contains(letter));
    }

    // ---------------------------------------------------------------- Réseau
    private static void NetworkDiagnostics(SystemInfo s, BufferbloatSummary? bb, Action<DiagItem> add)
    {
        var eth = s.ActiveEthernet;
        if (eth != null)
        {
            var slow = eth.SpeedBps > 0 && eth.SpeedBps < 1_000_000_000;
            var half = eth.FullDuplex == false;
            add(new DiagItem
            {
                Id = "D11",
                Title = "Câble Ethernet",
                Status = slow || half ? DiagStatus.Warning : DiagStatus.Ok,
                Penalty = slow || half ? 8 : 0,
                Detail = $"{eth.Description} : lien à {FormatSpeed(eth.SpeedBps)}{(half ? ", half duplex" : "")}.",
                Advice = slow || half ? "Un lien sous 1 Gbit/s vient presque toujours d'un câble ou d'un port abîmé : change de câble (catégorie 5e ou mieux) ou de port sur la box." : "",
            });
        }

        if (s.UsesWifiOnly)
        {
            add(new DiagItem
            {
                Id = "D12",
                Title = "Connexion Wi-Fi",
                Status = DiagStatus.Warning,
                Penalty = 5,
                Detail = $"Tu joues en Wi-Fi ({s.ActiveWifi!.Description}) : plus de jitter et de pertes qu'en câble.",
                Advice = "Un câble Ethernet (ou un kit CPL) est le meilleur « tweak » réseau possible. Sinon, rapproche-toi de la box et utilise le 5 GHz.",
            });
        }

        add(bb == null
            ? new DiagItem { Id = "D13", Title = "Bufferbloat (lag quand quelqu'un télécharge)", Status = DiagStatus.Info, Detail = "Pas encore mesuré.", Advice = "Lance le test dans l'onglet Réseau." }
            : new DiagItem
            {
                Id = "D13",
                Title = "Bufferbloat (lag quand quelqu'un télécharge)",
                Status = bb.Grade is "A+" or "A" ? DiagStatus.Ok : bb.Grade == "B" ? DiagStatus.Warning : DiagStatus.Bad,
                Penalty = bb.Grade is "A+" or "A" ? 0 : bb.Grade == "B" ? 3 : 8,
                Detail = $"Note {bb.Grade} : ping {bb.IdleMs:0} ms au repos → {bb.LoadedMs:0} ms pendant un téléchargement ({bb.DownloadMbps:0} Mbit/s).",
                Advice = bb.Grade is "A+" or "A" ? "" : "Le remède est sur la box/routeur : active la QoS / SQM (« Smart Queue », « cake », « fq_codel ») si elle existe. Windows n'y peut rien.",
            });
    }

    public static string FormatSpeed(long bps) => bps switch
    {
        >= 1_000_000_000 => $"{bps / 1e9:0.#} Gbit/s",
        >= 1_000_000 => $"{bps / 1e6:0} Mbit/s",
        > 0 => $"{bps / 1e3:0} kbit/s",
        _ => "vitesse inconnue",
    };

    // ---------------------------------------------------------------- Anti-cheat
    private static void AntiCheatDiagnostics(SystemInfo s, Action<DiagItem> add)
    {
        var sw = s.Software;
        var sec = s.Security;
        var needsChecks = sw.HasFaceitOrVanguard;
        add(new DiagItem
        {
            Id = "D14",
            Title = "Anti-cheats détectés",
            Status = DiagStatus.Info,
            Detail = sw.AntiCheats.Count > 0
                ? $"{string.Join(", ", sw.AntiCheats)} : TuneOptimization ne touche jamais à leurs services."
                : "Aucun anti-cheat noyau détecté.",
        });

        if (!needsChecks) return;

        add(new DiagItem
        {
            Id = "D14a",
            Title = "Secure Boot (exigé par FACEIT / Vanguard)",
            Status = sec.SecureBoot switch { true => DiagStatus.Ok, false => DiagStatus.Bad, _ => DiagStatus.Info },
            Detail = sec.SecureBoot switch
            {
                true => "Actif.",
                false => "Désactivé selon Windows : FACEIT l'exige depuis le 25/11/2025, tu risques d'être bloqué.",
                _ => "État inconnu.",
            },
            Advice = sec.SecureBoot == false
                ? "Vérifie avec Win+R → msinfo32 → « État du démarrage sécurisé ». Dans le BIOS : Boot → Secure Boot → Windows UEFI mode, et CSM désactivé (Windows doit être en UEFI/GPT)."
                : "",
        });

        add(new DiagItem
        {
            Id = "D14b",
            Title = "TPM 2.0 (exigé par FACEIT / Vanguard)",
            Status = sec.TpmPresent switch
            {
                true when sec.TpmVersion.StartsWith('2') => DiagStatus.Ok,
                true => DiagStatus.Bad,
                false => DiagStatus.Bad,
                _ => DiagStatus.Info,
            },
            Detail = sec.TpmPresent switch
            {
                true => $"TPM {sec.TpmVersion} présent.",
                false => "Aucun TPM actif.",
                _ => "Vérifiable seulement avec les droits admin.",
            },
            Advice = sec.TpmPresent == false ? "Active le TPM dans le BIOS : « Intel PTT » (Intel) ou « fTPM » (AMD)." : "",
        });

        var vbsOk = sec.VbsStatus == 2;
        add(new DiagItem
        {
            Id = "D14c",
            Title = "VBS + IOMMU (exigés par vagues par FACEIT)",
            Status = vbsOk && sec.IommuAvailable ? DiagStatus.Ok : DiagStatus.Warning,
            Detail = $"VBS : {(sec.VbsStatus switch { 2 => "actif", 1 => "activé mais pas en cours d'exécution", _ => "désactivé" })}. " +
                     $"IOMMU : {(sec.IommuAvailable ? "disponible" : "non disponible")}. Virtualisation du CPU : {(sec.VirtualizationFirmwareEnabled ? "activée" : "désactivée dans le BIOS")}.",
            Advice = vbsOk && sec.IommuAvailable
                ? ""
                : "FACEIT déploie l'obligation VBS + IOMMU par vagues (Elo élevé d'abord). Prépare-toi : dans le BIOS, active la virtualisation " +
                  "(« Intel Virtualization Technology » + « VT-d » chez Intel, « SVM » + « IOMMU » chez AMD). C'est aussi ce qu'il faut pour Windows Sandbox.",
        });
    }

    // ---------------------------------------------------------------- Logiciels
    private static void SoftwareDiagnostics(SystemInfo s, Action<DiagItem> add)
    {
        var sw = s.Software;
        if (sw.OldOptimizers.Count > 0)
        {
            add(new DiagItem
            {
                Id = "D15",
                Title = "Anciens optimiseurs",
                Status = DiagStatus.Warning,
                Penalty = 3,
                Detail = $"Détecté : {string.Join(", ", sw.OldOptimizers)}.",
                Advice = "Ces outils peuvent réappliquer leurs réglages en douce : désactive leurs optimisations (ou désinstalle-les) avant TuneOptimization. Leurs dégâts connus sont dans « Réparer les anciens tweaks ».",
            });
        }

        if (sw.Recorders.Count > 0)
        {
            add(new DiagItem
            {
                Id = "D16",
                Title = "Enregistreurs vidéo en arrière-plan",
                Status = DiagStatus.Warning,
                Penalty = Math.Min(10, 4 * sw.Recorders.Count),
                Detail = string.Join(" · ", sw.Recorders),
                Advice = "Un enregistreur en continu encode la vidéo pendant toute la partie. Coupe ceux dont tu ne te sers pas (onglet Optimisations → Programmes au démarrage).",
            });
        }

        if (!s.IsLaptop && !s.Cpu.IsX3DDualCcd && (s.Power.ActiveGuid == "381b4222-f694-41f0-9685-ff5bb260df2e" || s.Power.ActiveGuid == "a1841308-3541-4fab-bc81-f71556f20b4a"))
        {
            add(new DiagItem
            {
                Id = "D17",
                Title = "Plan d'alimentation",
                Status = DiagStatus.Info,
                Penalty = 2,
                Detail = $"Plan actif : « {s.Power.ActiveName} ».",
                Advice = "L'optimisation G1 propose le plan « Performances optimales » adapté à ton PC fixe.",
            });
        }

        add(new DiagItem
        {
            Id = "D18",
            Title = "« Ne pas déranger » pendant les jeux",
            Status = DiagStatus.Info,
            Detail = "Réglage stocké dans un format interne de Windows : TuneOptimization ne le modifie pas pour éviter de casser tes notifications.",
            Advice = "Paramètres → Système → Notifications → Activer automatiquement Ne pas déranger → « Lorsque je joue à un jeu ».",
        });
    }

    /// <summary>Score « état actuel » sur 100, avec le détail des points perdus.</summary>
    public static (int Score, List<string> Lost) Score(IEnumerable<DiagItem> diags, int pendingProven)
    {
        var lost = new List<string>();
        var score = 100;
        foreach (var d in diags.Where(d => d.Penalty > 0 && d.Status is DiagStatus.Bad or DiagStatus.Warning))
        {
            score -= d.Penalty;
            lost.Add($"−{d.Penalty} : {d.Title}");
        }

        var tweakPenalty = Math.Min(20, pendingProven * 2);
        if (tweakPenalty > 0)
        {
            score -= tweakPenalty;
            lost.Add($"−{tweakPenalty} : {pendingProven} optimisation(s) à gain prouvé pas encore en place");
        }

        return (Math.Clamp(score, 0, 100), lost);
    }
}
