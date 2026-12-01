using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using TuneOptimization.Core;
using TuneOptimization.Detection;
using TuneOptimization.Diagnostics;
using TuneOptimization.Engine;
using TuneOptimization.Measure;
using TuneOptimization.Tweaks;

namespace TuneOptimization;

public sealed class SelfTestOptions
{
    /// <summary>Machine d'intégration continue : pas de redémarrage de carte réseau, pas de DNS, pas de DISM.</summary>
    public bool Ci { get; set; }

    /// <summary>Teste aussi la désinstallation/réinstallation des applis (nécessite le Store et winget).</summary>
    public bool WithApps { get; set; }

    /// <summary>Saute les opérations longues (DISM).</summary>
    public bool Quick { get; set; }
}

/// <summary>
/// Autotest sans interface :
///  --detect   : analyse + aperçu en lecture seule (sans danger, même sans droits admin) ;
///  --selftest : applique un maximum d'optimisations, vérifie, annule TOUT, puis vérifie que chaque élément est revenu
///               exactement à son état d'origine. À lancer dans Windows Sandbox ou une VM jetable.
/// </summary>
public static class SelfTest
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task<int> DetectOnlyAsync(string outDir)
    {
        var sb = new StringBuilder();
        var fails = UnitChecks(sb);
        var sys = SystemDetector.Detect();
        var ctx = new TweakContext { Sys = sys, Choices = new UserChoices() };
        File.WriteAllText(Path.Combine(outDir, "detection.json"), JsonSerializer.Serialize(sys, Json));
        WriteHardware(sb, sys);
        WriteDiagnostics(sb, DiagnosticEngine.Run(sys));
        var catalog = Catalog.Build(ctx);
        sb.AppendLine($"== Catalogue : {catalog.Count} optimisations ({Catalog.Summary(catalog)})");
        foreach (var item in TweakEngine.Preview(catalog, ctx))
        {
            var state = item.Applicability.IsApplicable ? (item.NothingToDo ? "déjà en place" : "à appliquer") : $"{item.Applicability.State} : {item.Applicability.Reason}";
            sb.AppendLine($"[{item.Tweak.Id}] {item.Tweak.Title} — {Labels.Of(item.Tweak.Level)} — {Labels.Of(item.Tweak.Profiles)} — {state}");
            foreach (var l in item.Lines)
                sb.AppendLine($"     {(l.AlreadyOk ? "=" : "→")} {l.Text}   (actuel : {l.Current})");
        }

        sb.AppendLine();
        sb.AppendLine("== Mesures (fumée)");
        fails += await MeasureSmoke(sb, sys, ci: false);
        sb.AppendLine();
        sb.AppendLine(fails == 0 ? "RÉSULTAT : OK" : $"RÉSULTAT : {fails} ÉCHEC(S)");
        File.WriteAllText(Path.Combine(outDir, "rapport.txt"), sb.ToString(), Encoding.UTF8);
        return fails == 0 ? 0 : 1;
    }

    public static async Task<int> RunAsync(string outDir, SelfTestOptions o)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"TuneOptimization {AppInfo.Version} — autotest complet — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"Options : CI={o.Ci}, applis={o.WithApps}, rapide={o.Quick}");
        if (!Elevation.IsAdmin)
        {
            sb.AppendLine("ÉCHEC : l'autotest complet doit être lancé en administrateur.");
            File.WriteAllText(Path.Combine(outDir, "rapport.txt"), sb.ToString(), Encoding.UTF8);
            return 2;
        }

        var fails = UnitChecks(sb);
        var warnings = 0;

        var sys = SystemDetector.Detect();
        File.WriteAllText(Path.Combine(outDir, "detection.json"), JsonSerializer.Serialize(sys, Json));
        WriteHardware(sb, sys);
        WriteDiagnostics(sb, DiagnosticEngine.Run(sys));

        var ctx = new TweakContext { Sys = sys, Choices = new UserChoices { NoXbox = true, NoBluetooth = true, PauseWeeks = 1 } };
        var catalog = Catalog.Build(ctx);
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "V1", "APPPROV", "C6b", "C6c" };
        if (o.Quick) excluded.Add("C2");
        if (o.Ci) foreach (var id in new[] { "N2", "N3", "N4", "N5", "N6", "N7", "N8", "N9", "N14" }) excluded.Add(id);
        var selection = catalog
            .Where(t => !excluded.Contains(t.Id))
            .Where(t => o.WithApps || (t.Category != Category.Bloatware))
            .ToList();
        sb.AppendLine($"== Sélection : {selection.Count} optimisations sur {catalog.Count} ({Catalog.Summary(selection)})");

        // 1) Application
        var report = TweakEngine.Apply(selection, ctx, "Autotest", null, () => true, createRestorePoint: true, skipNetworkRestart: o.Ci);
        sb.AppendLine($"Point de restauration : {report.RestorePointMessage}");
        sb.AppendLine($"Sauvegarde : {report.SessionFile}");
        foreach (var r in report.Results)
        {
            sb.AppendLine($"[{r.Id}] {r.Title} : {r.StatusLabel}");
            foreach (var d in r.Details) sb.AppendLine($"     {d}");
        }

        var session = BackupStore.LoadAll().Last();
        var records = session.Entries.SelectMany(e => e.Records.Select(r => (Entry: e, Record: r))).ToList();
        foreach (var (entry, rec) in records.Where(x => x.Record.Status == "échec"))
        {
            var isFn = !rec.Reversible;
            if (isFn) warnings++;
            else fails++;
            sb.AppendLine($"{(isFn ? "AVERTISSEMENT" : "ÉCHEC")} application [{entry.TweakId}] {rec.Description} : {rec.Error}");
        }

        foreach (var (entry, rec) in records.Where(x => x.Record.Status == "appliquée (non vérifiée)"))
        {
            warnings++;
            sb.AppendLine($"AVERTISSEMENT non vérifié (redémarrage requis ?) [{entry.TweakId}] {rec.Description}");
        }

        // 2) Annulation complète
        var undo = TweakEngine.Undo(_ => true, null, skipNetworkRestart: o.Ci);
        sb.AppendLine($"== Annulation : {undo.Restored} remise(s), {undo.Failed} échec(s), {undo.NotReversible} non réversible(s)");
        foreach (var d in undo.Details) sb.AppendLine($"     {d}");
        fails += undo.Failed;

        // 3) Vérification : tout est revenu à l'état d'origine. Quand plusieurs actions touchent le même élément
        //    (ex. G4 et G18 sur la même valeur DirectX), seule la première capture est l'état d'origine réel.
        var after = BackupStore.LoadAll().First(s => s.Id == session.Id);
        int checkedCount = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in after.Entries)
        {
            foreach (var rec in entry.Records.Where(r => r.Reversible))
            {
                if (!seen.Add(Identity(rec))) continue;
                checkedCount++;
                bool ok;
                try
                {
                    ok = Restorers.AtOriginal(rec);
                }
                catch (Exception ex)
                {
                    ok = false;
                    rec.RestoreError = ex.Message;
                }

                if (!ok)
                {
                    fails++;
                    sb.AppendLine($"ÉCHEC retour à l'origine [{entry.TweakId}] {rec.Description} (origine : {string.Join(", ", rec.O.Select(kv => $"{kv.Key}={kv.Value}"))})");
                }
            }
        }

        sb.AppendLine($"== Vérification du retour à l'origine : {checkedCount} élément(s) contrôlé(s)");

        // 4) Mesures
        sb.AppendLine("== Mesures (fumée)");
        warnings += await MeasureSmoke(sb, sys, o.Ci);

        sb.AppendLine();
        sb.AppendLine($"RÉSULTAT : {(fails == 0 ? "OK" : $"{fails} ÉCHEC(S)")} — {warnings} avertissement(s)");
        File.WriteAllText(Path.Combine(outDir, "rapport.txt"), sb.ToString(), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "session.json"), JsonSerializer.Serialize(after, Json));
        return fails == 0 ? 0 : 1;
    }

    /// <summary>Élément système touché par une action (indépendamment de la valeur visée).</summary>
    private static string Identity(ActionRecord r) => r.Kind switch
    {
        "reg" or "nic" or "overlay" => $"reg|{r.Get("hive")}|{r.Get("path")}|{r.Get("name")}",
        "svc" => $"svc|{r.Get("service")}",
        "task" => $"task|{r.Get("task")}",
        "plan" => "plan",
        "tcp" => $"tcp|{r.Get("setting")}",
        "dns" => $"dns|{r.Get("guid")}",
        "bcd" => $"bcd|{r.Get("element")}",
        _ => $"{r.Kind}|{string.Join("|", r.P.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"))}",
    };

    // ------------------------------------------------------------------ tests unitaires embarqués
    private static int UnitChecks(StringBuilder sb)
    {
        int fails = 0;
        void Check(string name, bool ok)
        {
            sb.AppendLine($"{(ok ? "OK   " : "ÉCHEC")} test : {name}");
            if (!ok) fails++;
        }

        sb.AppendLine("== Tests unitaires");
        Check("RAM Corsair CMK16GX4M2E3200C16 → 3200", RamSpeed.FromPartNumber("CMK16GX4M2E3200C16") == 3200);
        Check("RAM G.Skill F4-3600C16D-16GTZNC → 3600", RamSpeed.FromPartNumber("F4-3600C16D-16GTZNC") == 3600);
        Check("RAM G.Skill F5-6000J3038F16GX2 → 6000", RamSpeed.FromPartNumber("F5-6000J3038F16GX2") == 6000);
        Check("RAM Kingston KF432C16BB/8 → 3200", RamSpeed.FromPartNumber("KF432C16BB/8") == 3200);
        Check("RAM Kingston KF556C40BBK2-32 → 5600", RamSpeed.FromPartNumber("KF556C40BBK2-32") == 5600);
        Check("RAM Kingston KF560C40BBK2-32 → 6000", RamSpeed.FromPartNumber("KF560C40BBK2-32") == 6000);
        Check("RAM Crucial BL2K8G32C16U4B → 3200", RamSpeed.FromPartNumber("BL2K8G32C16U4B") == 3200);
        Check("RAM TeamGroup TF3D416G3200HC16FDC01 → 3200", RamSpeed.FromPartNumber("TF3D416G3200HC16FDC01") == 3200);
        Check("RAM Patriot PVS416G320C6K → 3200", RamSpeed.FromPartNumber("PVS416G320C6K") == 3200);
        Check("RAM Samsung M378A1K43CB2-CTD → inconnue", RamSpeed.FromPartNumber("M378A1K43CB2-CTD") == null);
        Check("Canaux ChannelA/ChannelB → dual", RamSpeed.Channels(new List<RamModule>
        {
            new() { Locator = "ChannelA-DIMM2" }, new() { Locator = "ChannelB-DIMM2" },
        }) == "dual");
        Check("Canaux DIMM_A1/DIMM_A2 → single", RamSpeed.Channels(new List<RamModule>
        {
            new() { Locator = "DIMM_A1" }, new() { Locator = "DIMM_A2" },
        }) == "single");

        var gpu = new GpuInfo { Name = "Radeon RX 590 Series", Vendor = GpuVendor.Amd };
        SystemDetector.ClassifyGpu(gpu);
        Check("RX 590 → Polaris, sans ReBAR ni Anti-Lag 2", gpu.IsAmdLegacy && !gpu.SupportsReBar && !gpu.SupportsAntiLag2 && !gpu.IsIntegrated);
        var rdna = new GpuInfo { Name = "AMD Radeon RX 7800 XT", Vendor = GpuVendor.Amd };
        SystemDetector.ClassifyGpu(rdna);
        Check("RX 7800 XT → RDNA 3 avec ReBAR et Anti-Lag 2", rdna.Family == "RDNA 3" && rdna.SupportsReBar && rdna.SupportsAntiLag2);
        var arc = new GpuInfo { Name = "Intel(R) Arc(TM) B580 Graphics", Vendor = GpuVendor.Intel };
        SystemDetector.ClassifyGpu(arc);
        Check("Arc B580 → dédiée, ReBAR critique", !arc.IsIntegrated && arc.ReBarCritical);
        var uhd = new GpuInfo { Name = "Intel(R) UHD Graphics 630", Vendor = GpuVendor.Intel };
        SystemDetector.ClassifyGpu(uhd);
        Check("UHD 630 → intégrée", uhd.IsIntegrated);
        var apu = new GpuInfo { Name = "AMD Radeon(TM) Graphics", Vendor = GpuVendor.Amd };
        SystemDetector.ClassifyGpu(apu);
        Check("Radeon Graphics (APU) → intégrée", apu.IsIntegrated);
        var rtx = new GpuInfo { Name = "NVIDIA GeForce RTX 4070", Vendor = GpuVendor.Nvidia };
        SystemDetector.ClassifyGpu(rtx);
        Check("RTX 4070 → ReBAR supporté", rtx.SupportsReBar);

        var cpu = new CpuInfo { Name = "AMD Ryzen 9 7950X3D 16-Core Processor", Cores = 16 };
        Check("7950X3D → X3D bi-CCD", cpu.IsX3DDualCcd);
        Check("7800X3D → pas bi-CCD", !new CpuInfo { Name = "AMD Ryzen 7 7800X3D", Cores = 8 }.IsX3DDualCcd);

        var csv = new List<string> { "Application,ProcessID,MsBetweenPresents" };
        csv.AddRange(Enumerable.Range(0, 990).Select(_ => "cs2.exe,1,5.0"));
        csv.AddRange(Enumerable.Range(0, 10).Select(_ => "cs2.exe,1,20.0"));
        var fps = PresentMonRunner.ParseCsv(csv, "cs2.exe", "test");
        Check($"PresentMon : 1000 images → {fps.AvgFps:0} FPS moyen / {fps.Low1Fps:0} 1 % low", fps.Frames == 1000 && Math.Abs(fps.Low1Fps - 50) < 0.5 && fps.AvgFps > 190 && fps.AvgFps < 200);

        var q = DnsBench.BuildQuery(0x1234, "google.com");
        Check("Paquet DNS bien formé", q.Length == 28 && q[0] == 0x12 && q[1] == 0x34 && q[12] == 6);

        var rows = Comparison.Compare(
            new Snapshot { RamUsedMb = 4000, Processes = 150, RunningServices = 100, StartupItems = 10 },
            new Snapshot { RamUsedMb = 3950, Processes = 120, RunningServices = 99, StartupItems = 4 }, null, null);
        Check("Comparaison : 50 Mo de RAM en moins = aucun effet mesurable", rows[0].Verdict == "Aucun effet mesurable");
        Check("Comparaison : 30 processus en moins = mieux", rows[1].Verdict.StartsWith("Mieux"));
        return fails;
    }

    private static async Task<int> MeasureSmoke(StringBuilder sb, SystemInfo sys, bool ci)
    {
        int warnings = 0;
        try
        {
            var snap = await SystemMeter.MeasureAsync("test", 0, 2);
            sb.AppendLine($"OK    instantané : {snap.RamUsedMb:0} Mo de RAM utilisés, {snap.Processes} processus, {snap.RunningServices} services, {snap.StartupItems} au démarrage");
        }
        catch (Exception ex)
        {
            warnings++;
            sb.AppendLine($"AVERT instantané : {ex.Message}");
        }

        var relays = await SdrRelays.EuropeAsync(4);
        sb.AppendLine(relays.Count > 0
            ? $"OK    relais Valve Europe : {string.Join(", ", relays.Select(r => $"{r.Name} {r.Address}"))}"
            : "AVERT relais Valve : liste indisponible");
        if (relays.Count == 0) warnings++;

        var gateway = (sys.ActiveEthernet ?? sys.ActiveWifi)?.Gateway;
        foreach (var t in SdrRelays.Standard(gateway).Concat(relays.Take(2)))
        {
            var p = await PingTester.RunAsync(t, 10, 50);
            sb.AppendLine($"{(p.Measurable ? "OK   " : "AVERT")} ping {t.Name} [{p.Method}] : {p.Summary}");
            if (!p.Measurable) warnings++;
        }

        var dns = await DnsBench.RunAsync(DnsBench.Candidates((sys.ActiveEthernet ?? sys.ActiveWifi)?.DnsServers ?? new List<string>(), gateway).Take(3));
        foreach (var d in dns) sb.AppendLine($"OK    DNS {d.Name} : {d.Display}");
        if (!ci)
        {
            var bb = await BufferbloatTest.RunAsync();
            sb.AppendLine($"OK    bufferbloat : note {bb.Grade} ({bb.IdleMs:0} → {bb.LoadedMs:0} ms, {bb.DownloadMbps:0} Mbit/s)");
        }

        return warnings;
    }

    private static void WriteHardware(StringBuilder sb, SystemInfo s)
    {
        var ci = CultureInfo.GetCultureInfo("fr-FR");
        sb.AppendLine();
        sb.AppendLine("== Machine détectée");
        sb.AppendLine($"Windows : {s.Windows.FriendlyName} | admin : {s.IsAdmin} | {(s.IsLaptop ? "portable" : "fixe")} | Modern Standby : {s.ModernStandby}");
        sb.AppendLine($"CPU : {s.Cpu.Name} ({s.Cpu.Cores} cœurs / {s.Cpu.Threads} threads, hybride : {s.Cpu.IsHybrid}, X3D bi-CCD : {s.Cpu.IsX3DDualCcd})");
        foreach (var g in s.Gpus)
            sb.AppendLine($"GPU : {g.Name} [{g.Family}] intégrée={g.IsIntegrated} pilote {g.DriverVersion} du {g.DriverDate?.ToString("d", ci)} BAR max {g.MaxBarMb} Mo ReBAR={g.ReBarActive?.ToString() ?? "?"}");
        sb.AppendLine($"HAGS : supporté={s.HagsSupported?.ToString() ?? "?"} actif={s.HagsEnabled?.ToString() ?? "?"}");
        sb.AppendLine($"RAM : {s.Ram.TotalGb:0} Go {s.Ram.Type} à {s.Ram.ConfiguredSpeed} MHz, prévue {s.Ram.RatedSpeed?.ToString(ci) ?? "?"} MHz ({s.Ram.RatedSpeedSource}), canaux : {s.Ram.Channels}");
        foreach (var d in s.Displays) sb.AppendLine($"Écran : {d.MonitorName} sur {d.AdapterName} {d.Width}×{d.Height} {d.CurrentHz}/{d.MaxHz} Hz principal={d.Primary}");
        foreach (var d in s.Disks) sb.AppendLine($"Disque : {d.Model} {d.Media} {d.Bus} {d.SizeGb:0} Go lettres={string.Join("", d.Letters)}");
        foreach (var a in s.Adapters) sb.AppendLine($"Réseau : {a.Name} ({a.Description}) {(a.IsWifi ? "Wi-Fi" : "Ethernet")} actif={a.IsUp} {a.SpeedBps / 1e6:0} Mbit/s {a.Vendor} clé={(a.ClassKey.Length > 0 ? "ok" : "absente")} DNS={string.Join(",", a.DnsServers)} passerelle={a.Gateway}");
        sb.AppendLine($"Périphériques : BT={s.Peripherals.HasBluetoothRadio} imprimante={s.Peripherals.HasPhysicalPrinter} biométrie={s.Peripherals.HasBiometric} carte à puce={s.Peripherals.HasSmartCardReader} manette Xbox={s.Peripherals.HasXboxController} NPU={s.Peripherals.HasNpu}");
        sb.AppendLine($"Sécurité : SecureBoot={s.Security.SecureBoot?.ToString() ?? "?"} TPM={s.Security.TpmPresent?.ToString() ?? "?"} {s.Security.TpmVersion} VBS={s.Security.VbsStatus} HVCI={s.Security.HvciRunning} IOMMU={s.Security.IommuAvailable} VT={s.Security.VirtualizationFirmwareEnabled} BitLocker={s.Security.BitLockerOn?.ToString() ?? "?"}");
        sb.AppendLine($"Carte mère : {s.Board.Manufacturer} {s.Board.Product} BIOS {s.Board.BiosVersion} ({s.Board.BiosDate?.ToString("d", ci)})");
        sb.AppendLine($"Alimentation : {s.Power.ActiveName} ({s.Power.ActiveGuid}) tiers={s.Power.IsThirdParty}");
        sb.AppendLine($"Anti-cheats : {string.Join(", ", s.Software.AntiCheats)} | virtualisation : {string.Join(", ", s.Software.VirtualizationUsers)}");
        sb.AppendLine($"Anciens optimiseurs : {string.Join(", ", s.Software.OldOptimizers)} | enregistreurs : {string.Join(" ; ", s.Software.Recorders)}");
        sb.AppendLine($"Applis Store : {s.Software.Appx.Count} | tâches planifiées : {s.Software.ScheduledTasks.Count} | services : {s.Software.Services.Count} | winget : {s.Software.WingetAvailable}");
        sb.AppendLine($"Démarrage : {string.Join(" ; ", s.Software.Startup.Select(e => $"{e.Name} [{e.Advice}{(e.Enabled ? "" : ", désactivé")}]"))}");
        sb.AppendLine($"Jeux : {string.Join(" ; ", s.Software.Games.Select(g => $"{g.Name} ({g.Launcher}{(g.Exe != null ? ", exe ok" : "")})"))}");
        sb.AppendLine();
    }

    private static void WriteDiagnostics(StringBuilder sb, List<DiagItem> diags)
    {
        sb.AppendLine("== Diagnostics");
        foreach (var d in diags)
        {
            sb.AppendLine($"[{d.Icon}] {d.Title} : {d.Detail}");
            if (d.Advice.Length > 0) sb.AppendLine($"     → {d.Advice}");
        }

        var (score, lost) = DiagnosticEngine.Score(diags, 0);
        sb.AppendLine($"Score (hors optimisations) : {score}/100 {string.Join(" ; ", lost)}");
        sb.AppendLine();
    }
}
