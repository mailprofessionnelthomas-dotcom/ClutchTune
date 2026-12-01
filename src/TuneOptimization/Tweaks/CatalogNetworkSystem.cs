using System.Globalization;
using TuneOptimization.Core;
using TuneOptimization.Detection;
using Microsoft.Win32;

namespace TuneOptimization.Tweaks;

public static partial class Catalog
{
    private static readonly string[] EnergyKeywords =
    {
        "*EEE", "EEE", "EEELinkAdvertisement", "AdvancedEEE", "EnableGreenEthernet", "GigaLite", "PowerSavingMode",
        "AutoDisableGigabit", "ULPMode", "SipsEnabled", "EnableK1", "ReduceSpeedOnPowerDown", "EnableDynamicPowerGating",
        "EnableConnectedPowerGating", "*SelectiveSuspend", "SavePowerNowEnabled",
    };

    private static readonly string[] WakeKeywords = { "*WakeOnMagicPacket", "*WakeOnPattern", "S5WakeOnLan", "WakeOnLink" };

    /// <summary>Met un réglage avancé à la valeur visée, seulement s'il existe sur la carte et que la valeur est autorisée.</summary>
    private static IEnumerable<TweakAction> NicSet(NetAdapterInfo a, string keyword, string value)
    {
        if (a.ClassKey.Length == 0 || !NicHelper.HasParam(a.ClassKey, keyword)) yield break;
        var allowed = NicHelper.EnumValues(a.ClassKey, keyword);
        if (allowed.Count > 0 && !allowed.ContainsKey(value)) yield break;
        yield return new NicPropAction(a.Name, a.ClassKey, keyword, value);
    }

    private static List<TweakAction> NicSetAll(TweakContext c, Func<NetAdapterInfo, bool> filter, IEnumerable<string> keywords, string value) =>
        c.Sys.Adapters.Where(filter).SelectMany(a => keywords.SelectMany(k => NicSet(a, k, value))).ToList();

    private static Applicability HasActions(List<TweakAction> actions, string reason) => actions.Count > 0 ? Yes : No(reason);

    // =====================================================================================================
    // RÉSEAU
    // =====================================================================================================
    private static IEnumerable<Tweak> Network()
    {
        const string restart = " La carte réseau redémarre (coupure de quelques secondes).";

        yield return new Tweak
        {
            Id = "N1",
            Category = Category.Network,
            Title = "Partage P2P des mises à jour désactivé",
            Description = "Optimisation de la distribution en mode « HTTP seul » : ton PC n'envoie plus de morceaux de mises à jour à d'autres PC. Le service reste actif.",
            Gain = "Ton upload n'est plus grignoté en douce pendant tes parties.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Source = "S19",
            Actions = _ => new TweakAction[] { D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0) },
        };

        yield return new Tweak
        {
            Id = "N2",
            Category = Category.Network,
            Title = "Windows ne peut plus éteindre la carte réseau",
            Description = "Décoche « Autoriser l'ordinateur à éteindre ce périphérique » (Ethernet, et Wi-Fi sur PC fixe)." + restart,
            Gain = "Moins de micro-coupures et de réveils lents de la carte.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            When = c => HasActions(NicPower(c), "Aucune carte réseau physique compatible."),
            Actions = NicPower,
        };

        yield return new Tweak
        {
            Id = "N3",
            Category = Category.Network,
            Title = "Économies d'énergie Ethernet coupées (EEE, Green Ethernet…)",
            Description = "EEE, Green Ethernet, Advanced EEE, Gigabit Lite, Power Saving Mode, Ultra Low Power, PCIe Link Power Saving (K1)… " +
                          "Seulement les options présentes sur ta carte." + restart,
            Gain = "Évite les coupures et pics de latence quand le lien se réveille (cas connu sur Intel I225/I226 et Realtek).",
            Level = Level.Proven,
            Profiles = ProfileSet.GA,
            When = c => HasActions(NicSetAll(c, a => a.IsEthernet, EnergyKeywords, "0"), "Aucune option d'économie d'énergie sur ta carte Ethernet."),
            Actions = c => NicSetAll(c, a => a.IsEthernet, EnergyKeywords, "0"),
        };

        yield return new Tweak
        {
            Id = "N4",
            Category = Category.Network,
            Title = "Réveil par le réseau (Wake-on-LAN) désactivé",
            Description = "La carte ne réveille plus le PC.",
            Gain = "Plus de réveils intempestifs. Revers : plus de démarrage à distance.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = c => HasActions(NicSetAll(c, a => a.IsEthernet, WakeKeywords, "0"), "Option absente."),
            Actions = c => NicSetAll(c, a => a.IsEthernet, WakeKeywords, "0"),
        };

        yield return new Tweak
        {
            Id = "N5",
            Category = Category.Network,
            Title = "Modération des interruptions désactivée",
            Description = "La carte prévient le CPU à chaque paquet au lieu de les regrouper." + restart,
            Gain = "Quelques microsecondes de latence en moins, un peu plus de CPU. Effet rarement mesurable.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = c => HasActions(NicSetAll(c, a => a.IsEthernet, new[] { "*InterruptModeration" }, "0"), "Option absente."),
            Actions = c => NicSetAll(c, a => a.IsEthernet, new[] { "*InterruptModeration" }, "0"),
        };

        yield return new Tweak
        {
            Id = "N6",
            Category = Category.Network,
            Title = "Contrôle de flux désactivé",
            Description = "Les trames « pause » Ethernet ne ralentissent plus la carte." + restart,
            Gain = "Marginal à la maison.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = c => HasActions(NicSetAll(c, a => a.IsEthernet, new[] { "*FlowControl" }, "0"), "Option absente."),
            Actions = c => NicSetAll(c, a => a.IsEthernet, new[] { "*FlowControl" }, "0"),
        };

        yield return new Tweak
        {
            Id = "N7",
            Category = Category.Network,
            Title = "Tampons de réception / émission agrandis",
            Description = "Jusqu'à 2048 (limité au maximum autorisé par ta carte)." + restart,
            Gain = "Moins de paquets perdus lors des rafales. Quelques Ko de RAM.",
            Level = Level.Marginal,
            Profiles = ProfileSet.Agressif,
            When = c => HasActions(Buffers(c), "Tampons déjà au maximum ou option absente."),
            Actions = Buffers,
        };

        yield return new Tweak
        {
            Id = "N8",
            Category = Category.Network,
            Title = "Wi-Fi réglé pour la latence",
            Description = "Fusion des paquets (packet coalescing) coupée, itinérance au minimum (moins de scans). " +
                          "Le plan d'alimentation TuneOptimization met aussi la carte Wi-Fi en performances maximales." + restart,
            Gain = "Moins de jitter en Wi-Fi. Le vrai remède reste un câble.",
            Level = Level.Proven,
            Profiles = ProfileSet.GA,
            When = c => c.Sys.ActiveWifi == null ? No("Pas de Wi-Fi en cours d'utilisation.") : HasActions(Wifi(c), "Options absentes sur ta carte Wi-Fi."),
            Actions = Wifi,
        };

        yield return new Tweak
        {
            Id = "N9",
            Category = Category.Network,
            Title = "Wi-Fi : scan en arrière-plan coupé",
            Description = "Coupe la configuration automatique Wi-Fi : plus de scan toutes les ~60 s (pics de ping), MAIS plus de reconnexion automatique.",
            Gain = "Supprime les pics de ping réguliers en Wi-Fi.",
            Level = Level.Risky,
            Profiles = ProfileSet.None,
            Warning = "Tu devras annuler (ou réactiver) pour te reconnecter à un autre réseau Wi-Fi.",
            When = c => c.Sys.ActiveWifi == null ? No("Pas de Wi-Fi en cours d'utilisation.") : Yes,
            Actions = c => c.Sys.Adapters.Where(a => a.IsWifi && a.IsUp && Guid.TryParse(a.Guid, out _))
                .Select(a => (TweakAction)new WlanAutoConfigAction(a.Name, Guid.Parse(a.Guid), false)).ToList(),
        };

        yield return new Tweak
        {
            Id = "N11",
            Category = Category.Network,
            Title = "Réglages TCP vérifiés (autotuning normal, RSS actif)",
            Description = "Remet l'autotuning de la fenêtre TCP sur « normal » et la répartition sur plusieurs cœurs (RSS) si un ancien tweak les a cassés.",
            Gain = "Débit correct en téléchargement.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[] { new TcpGlobalAction("autotuninglevel", "normal"), new TcpGlobalAction("rss", "enabled") },
        };

        yield return new Tweak
        {
            Id = "N12",
            Category = Category.Network,
            Title = "Priorité réseau (DSCP 46) pour tes jeux",
            Description = "Stratégie QoS Windows qui marque les paquets de tes jeux.",
            Gain = "Utile SEULEMENT si ton routeur respecte le DSCP (rare sur les box FAI).",
            Level = Level.Marginal,
            Profiles = ProfileSet.None,
            When = c => c.Sys.Software.Games.Any(g => g.Exe != null) ? Yes : No("Aucun jeu avec exécutable connu trouvé."),
            Actions = c => c.Sys.Software.Games.Where(g => g.Exe != null)
                .Select(g => Path.GetFileName(g.Exe!))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(exe => (TweakAction)new QosAction($"TuneOptimization - {exe}", exe, 46))
                .ToList(),
        };

        yield return new Tweak
        {
            Id = "N14",
            Category = Category.Network,
            Title = "Préférer IPv4 à IPv6 (méthode Microsoft)",
            Description = "DisabledComponents = 0x20 : IPv6 reste actif mais IPv4 passe en premier. À utiliser seulement si l'IPv6 de ta box pose problème. Couper IPv6 complètement est déconseillé par Microsoft.",
            Gain = "Corrige des lenteurs quand l'IPv6 du FAI est défaillant ; aucun effet sinon.",
            Level = Level.Marginal,
            Profiles = ProfileSet.None,
            NeedsReboot = true,
            Source = "S28",
            Actions = _ => new TweakAction[] { D(HKLM, @"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters", "DisabledComponents", 0x20) },
        };
    }

    private static List<TweakAction> NicPower(TweakContext c) =>
        c.Sys.Adapters
            .Where(a => a.ClassKey.Length > 0 && (a.IsEthernet || (a.IsWifi && !c.Sys.IsLaptop)))
            .Select(a => (TweakAction)new NicPropAction(a.Name, a.ClassKey, "PnPCapabilities", "24") { IsDword = true })
            .ToList();

    private static List<TweakAction> Buffers(TweakContext c)
    {
        var list = new List<TweakAction>();
        foreach (var a in c.Sys.Adapters.Where(x => x.IsEthernet && x.ClassKey.Length > 0))
        {
            foreach (var kw in new[] { "*ReceiveBuffers", "*TransmitBuffers" })
            {
                if (!NicHelper.HasParam(a.ClassKey, kw)) continue;
                var range = NicHelper.IntRange(a.ClassKey, kw);
                if (range == null) continue;
                var target = Math.Min(range.Value.Max, 2048);
                var current = int.TryParse(NicHelper.CurrentRaw(a.ClassKey, kw), out var cur) ? cur : 0;
                if (current >= target) continue;
                list.Add(new NicPropAction(a.Name, a.ClassKey, kw, target.ToString(CultureInfo.InvariantCulture)));
            }
        }

        return list;
    }

    private static List<TweakAction> Wifi(TweakContext c)
    {
        var list = new List<TweakAction>();
        foreach (var a in c.Sys.Adapters.Where(x => x.IsWifi && x.IsUp))
        {
            list.AddRange(NicSet(a, "*PacketCoalescing", "0"));
            if (a.Vendor == "Intel") list.AddRange(NicSet(a, "RoamAggressiveness", "0"));
        }

        return list;
    }

    /// <summary>Optimisation créée après le test DNS (onglet Réseau) : sauvegardée et annulable comme les autres.</summary>
    public static Tweak DnsTweak(NetAdapterInfo adapter, string[] servers, string label) => new()
    {
        Id = "N10",
        Category = Category.Network,
        Title = $"DNS {label} sur « {adapter.Name} »",
        Description = "Serveurs DNS choisis après le test de vitesse. Accélère la résolution des noms (sites, connexion aux launchers). Ne change PAS ton ping en jeu.",
        Gain = "Pages et connexions plus rapides.",
        Level = Level.Marginal,
        Profiles = ProfileSet.None,
        Actions = _ => new TweakAction[] { new DnsAction(adapter.Name, adapter.Guid, servers) },
    };

    // =====================================================================================================
    // NETTOYAGE
    // =====================================================================================================
    private static IEnumerable<Tweak> Cleanup()
    {
        yield return new Tweak
        {
            Id = "C1",
            Category = Category.Cleanup,
            Title = "Fichiers temporaires supprimés",
            Description = "Dossiers TEMP de ton compte et de Windows (fichiers de plus de 24 h, ceux en cours d'utilisation sont ignorés).",
            Gain = "Espace disque. Aucun FPS en plus.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Reversible = false,
            Actions = _ => new TweakAction[]
            {
                new FuncAction("Suppression des fichiers temporaires", _ =>
                {
                    long freed = CleanFolder(Path.GetTempPath(), TimeSpan.FromHours(24));
                    freed += CleanFolder(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"), TimeSpan.FromHours(24));
                    Log.Info($"Fichiers temporaires : {freed / 1048576.0:0} Mo libérés.");
                }),
            },
        };

        yield return new Tweak
        {
            Id = "C2",
            Category = Category.Cleanup,
            Title = "Nettoyage des composants Windows Update (DISM)",
            Description = "Supprime les anciennes versions des composants remplacées par les mises à jour (sans /ResetBase : les mises à jour restent désinstallables). Peut prendre plusieurs minutes.",
            Gain = "Souvent plusieurs Go libérés.",
            Level = Level.Proven,
            Profiles = ProfileSet.GA,
            Reversible = false,
            When = c => c.Sys.IsAdmin ? Yes : No("Droits admin nécessaires."),
            Actions = _ => new TweakAction[]
            {
                FuncAction.Command("Nettoyage des composants (DISM /StartComponentCleanup)", Proc.Sys("dism.exe"),
                    "/Online /Cleanup-Image /StartComponentCleanup /NoRestart", 3_600_000, 3010),
            },
        };

        yield return new Tweak
        {
            Id = "C3",
            Category = Category.Cleanup,
            Title = "Cache de l'optimisation de distribution vidé",
            Description = "Morceaux de mises à jour gardés pour être partagés.",
            Gain = "Espace disque.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Reversible = false,
            Actions = _ => new TweakAction[]
            {
                new FuncAction("Vidage du cache d'optimisation de distribution", _ =>
                {
                    var r = Proc.PowerShell("Delete-DeliveryOptimizationCache -Force -ErrorAction Stop", 300_000);
                    if (!r.Ok) throw new InvalidOperationException(r.All.Trim());
                }),
            },
        };

        yield return new Tweak
        {
            Id = "C4",
            Category = Category.Cleanup,
            Title = "Assistant de stockage activé (mensuel)",
            Description = "Windows vide tout seul les fichiers temporaires chaque mois. Ne touche ni à la corbeille ni aux Téléchargements.",
            Gain = "Entretien automatique.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            Actions = _ =>
            {
                const string sp = @"Software\Microsoft\Windows\CurrentVersion\StorageSense\Parameters\StoragePolicy";
                return new TweakAction[]
                {
                    D(HKCU, sp, "01", 1), D(HKCU, sp, "04", 1), D(HKCU, sp, "08", 0), D(HKCU, sp, "32", 0), D(HKCU, sp, "2048", 30),
                };
            },
        };

        yield return new Tweak
        {
            Id = "C5",
            Category = Category.Cleanup,
            Title = "TRIM des SSD vérifié",
            Description = "Active le TRIM s'il a été coupé, et l'optimisation planifiée des disques.",
            Gain = "Performances du SSD stables dans le temps.",
            Level = Level.Proven,
            Profiles = ProfileSet.All,
            When = c => c.Sys.Disks.Any(d => d.Media == "SSD") ? Yes : No("Pas de SSD détecté."),
            Actions = c =>
            {
                var list = new List<TweakAction> { new TrimAction() };
                const string defrag = @"\Microsoft\Windows\Defrag\ScheduledDefrag";
                if (c.Sys.Software.ScheduledTasks.Contains(defrag)) list.Add(new TaskAction(defrag, true));
                return list;
            },
        };

        yield return new Tweak
        {
            Id = "C6",
            Category = Category.Cleanup,
            Title = "Vider la corbeille",
            Description = "Suppression DÉFINITIVE du contenu de la corbeille.",
            Gain = "Espace disque.",
            Level = Level.Risky,
            Profiles = ProfileSet.None,
            Reversible = false,
            Warning = "Irréversible : ce qui est dans la corbeille est perdu.",
            Actions = _ => new TweakAction[]
            {
                new FuncAction("Corbeille vidée", _ =>
                {
                    var hr = Native.SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4);
                    if (hr != 0 && hr != unchecked((int)0x8000FFFF)) throw new InvalidOperationException($"Code {hr:X}");
                }),
            },
        };

        yield return new Tweak
        {
            Id = "C6b",
            Category = Category.Cleanup,
            Title = "Supprimer l'ancienne installation de Windows (Windows.old)",
            Description = "Via le Nettoyage de disque de Windows.",
            Gain = "Souvent 10 à 30 Go.",
            Level = Level.Risky,
            Profiles = ProfileSet.None,
            Reversible = false,
            Warning = "Irréversible : tu ne pourras plus revenir à la version précédente de Windows.",
            When = _ => Directory.Exists(Path.Combine(Path.GetPathRoot(Environment.SystemDirectory) ?? @"C:\", "Windows.old"))
                ? Yes
                : No("Pas de dossier Windows.old."),
            Actions = _ => new TweakAction[]
            {
                new FuncAction("Suppression de Windows.old (Nettoyage de disque)", _ =>
                {
                    const string key = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Previous Installations";
                    Reg.Write(HKLM, key, "StateFlags0099", RegistryValueKind.DWord, "2");
                    try
                    {
                        Proc.Run(Proc.Sys("cleanmgr.exe"), "/sagerun:99", 3_600_000);
                    }
                    finally
                    {
                        Reg.Delete(HKLM, key, "StateFlags0099");
                    }
                }),
            },
        };

        yield return new Tweak
        {
            Id = "C6c",
            Category = Category.Cleanup,
            Title = "Nettoyage profond des composants (DISM /ResetBase)",
            Description = "Comme C2, mais en supprimant aussi la possibilité de désinstaller les mises à jour déjà installées.",
            Gain = "Un peu plus d'espace que C2.",
            Level = Level.Risky,
            Profiles = ProfileSet.None,
            Reversible = false,
            Warning = "Irréversible : les mises à jour installées ne pourront plus être désinstallées.",
            When = c => c.Sys.IsAdmin ? Yes : No("Droits admin nécessaires."),
            Actions = _ => new TweakAction[]
            {
                FuncAction.Command("Nettoyage profond (DISM /ResetBase)", Proc.Sys("dism.exe"),
                    "/Online /Cleanup-Image /StartComponentCleanup /ResetBase /NoRestart", 3_600_000, 3010),
            },
        };

        yield return new Tweak
        {
            Id = "C7",
            Category = Category.Cleanup,
            Title = "Vider les caches de shaders (réparation)",
            Description = "DirectX, AMD, NVIDIA, Intel. À faire seulement après une mise à jour de pilote qui provoque des bugs graphiques.",
            Gain = "Répare des caches corrompus. Sinon : saccades le temps que les jeux les reconstruisent.",
            Level = Level.Risky,
            Profiles = ProfileSet.None,
            Reversible = false,
            Warning = "Les premières parties après le vidage peuvent saccader le temps de recompiler les shaders.",
            Actions = _ => new TweakAction[]
            {
                new FuncAction("Caches de shaders vidés", _ =>
                {
                    var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    var common = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                    long freed = 0;
                    foreach (var dir in new[]
                             {
                                 Path.Combine(local, "D3DSCache"), Path.Combine(local, @"AMD\DxCache"), Path.Combine(local, @"AMD\DxcCache"),
                                 Path.Combine(local, @"AMD\VkCache"), Path.Combine(local, @"AMD\GLCache"), Path.Combine(local, @"NVIDIA\DXCache"),
                                 Path.Combine(local, @"NVIDIA\GLCache"), Path.Combine(common, @"NVIDIA Corporation\NV_Cache"),
                                 Path.Combine(local, @"Intel\ShaderCache"),
                             })
                        freed += CleanFolder(dir, TimeSpan.Zero);
                    Log.Info($"Caches de shaders : {freed / 1048576.0:0} Mo libérés.");
                }),
            },
        };
    }

    /// <summary>Supprime le contenu d'un dossier (fichiers plus vieux que minAge), en ignorant les fichiers verrouillés.</summary>
    public static long CleanFolder(string dir, TimeSpan minAge)
    {
        long freed = 0;
        if (!Directory.Exists(dir)) return 0;
        var limit = DateTime.Now - minAge;
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                try
                {
                    var fi = new FileInfo(file);
                    if (fi.LastWriteTime > limit) continue;
                    var size = fi.Length;
                    fi.Attributes = FileAttributes.Normal;
                    fi.Delete();
                    freed += size;
                }
                catch
                {
                    // fichier utilisé : on passe
                }
            }

            foreach (var sub in Directory.EnumerateDirectories(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                         .OrderByDescending(d => d.Length))
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(sub).Any()) Directory.Delete(sub);
                }
                catch
                {
                    // dossier utilisé : on passe
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Nettoyage de {dir} : {ex.Message}");
        }

        return freed;
    }

    // =====================================================================================================
    // WINDOWS UPDATE (jamais coupé)
    // =====================================================================================================
    private static IEnumerable<Tweak> WindowsUpdate()
    {
        const string ux = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";

        yield return new Tweak
        {
            Id = "U1",
            Category = Category.WindowsUpdate,
            Title = "Mettre Windows Update en pause",
            Description = "Pause de 1 à 5 semaines (réglable dans l'onglet), comme le bouton des Paramètres. Les mises à jour reprennent toutes seules à la fin.",
            Gain = "Pas de mise à jour surprise pendant une semaine de tournoi.",
            Level = Level.Marginal,
            Profiles = ProfileSet.None,
            Actions = c =>
            {
                var start = DateTime.UtcNow;
                var end = start.AddDays(7 * Math.Clamp(c.Choices.PauseWeeks, 1, 5));
                string Iso(DateTime d) => d.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
                return new TweakAction[]
                {
                    S(HKLM, ux, "PauseUpdatesStartTime", Iso(start)),
                    S(HKLM, ux, "PauseUpdatesExpiryTime", Iso(end)),
                    S(HKLM, ux, "PauseFeatureUpdatesStartTime", Iso(start)),
                    S(HKLM, ux, "PauseFeatureUpdatesEndTime", Iso(end)),
                    S(HKLM, ux, "PauseQualityUpdatesStartTime", Iso(start)),
                    S(HKLM, ux, "PauseQualityUpdatesEndTime", Iso(end)),
                };
            },
        };

        yield return new Tweak
        {
            Id = "U2",
            Category = Category.WindowsUpdate,
            Title = "Windows Update n'installe plus de pilotes",
            Description = "Empêche Windows Update d'écraser ton pilote AMD/NVIDIA par une version plus ancienne. Revers : chipset et autres pilotes à mettre à jour toi-même.",
            Gain = "Ton pilote graphique reste celui que tu as choisi.",
            Level = Level.Proven,
            Profiles = ProfileSet.GA,
            Source = "S26",
            When = c => c.Sys.Windows.IsHome ? No("Sans effet sur Windows Famille (stratégie réservée à Pro et plus).") : Yes,
            NotByDefault = c => c.Sys.IsLaptop
                ? "Portable : les pilotes du fabricant passent souvent par Windows Update."
                : !c.Sys.HasDedicatedGpu ? "Pas de carte graphique dédiée." : null,
            Actions = _ => new TweakAction[] { D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate", "ExcludeWUDriversInQualityUpdate", 1) },
        };

        yield return new Tweak
        {
            Id = "U3",
            Category = Category.WindowsUpdate,
            Title = "Pas de redémarrage automatique pendant que tu joues",
            Description = "Heures d'activité de 8 h à 2 h, et pas de redémarrage automatique quand une session est ouverte.",
            Gain = "Plus de redémarrage surprise.",
            Level = Level.Marginal,
            Profiles = ProfileSet.All,
            Actions = _ => new TweakAction[]
            {
                D(HKLM, ux, "SmartActiveHoursState", 0),
                D(HKLM, ux, "ActiveHoursStart", 8),
                D(HKLM, ux, "ActiveHoursEnd", 2),
                D(HKLM, @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU", "NoAutoRebootWithLoggedOnUsers", 1),
            },
        };
    }

    // =====================================================================================================
    // SÉCURITÉ (jamais dans un profil)
    // =====================================================================================================
    private static IEnumerable<Tweak> Security()
    {
        yield return new Tweak
        {
            Id = "V1",
            Category = Category.Security,
            Title = "Désactiver VBS / Intégrité de la mémoire",
            Description = "Coupe la sécurité basée sur la virtualisation et l'intégrité de la mémoire (HVCI).",
            Gain = "2 à 10 % de FPS quand le CPU limite (selon les jeux et le CPU).",
            Level = Level.Risky,
            Profiles = ProfileSet.None,
            NeedsReboot = true,
            Warning = "Enlève une couche de sécurité Windows. FACEIT et Riot Vanguard peuvent EXIGER VBS : tu risques de ne plus pouvoir jouer sur ces plateformes.",
            Source = "S6, S7, S3, S1",
            When = c =>
            {
                var sw = c.Sys.Software;
                if (sw.HasFaceitOrVanguard)
                    return Applicability.Lock($"{string.Join(" / ", sw.AntiCheats.Where(a => a.StartsWith("FACEIT") || a.Contains("Vanguard")))} installé : ils peuvent exiger VBS. On n'y touche pas.");
                if (sw.VirtualizationUsers.Count > 0)
                    return Applicability.Lock($"{string.Join(", ", sw.VirtualizationUsers)} a besoin de la virtualisation.");
                if (c.Sys.Security.VbsUefiLocked)
                    return No("VBS verrouillé par l'UEFI : impossible à désactiver depuis Windows.");
                if (c.Sys.Security.VbsStatus == 0 && !c.Sys.Security.HvciRunning)
                    return No("VBS est déjà désactivé.");
                return Yes;
            },
            Actions = _ => new TweakAction[]
            {
                D(HKLM, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0),
                D(HKLM, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0),
            },
        };
    }
}
