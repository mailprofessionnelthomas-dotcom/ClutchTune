using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using TuneOptimization.Core;
using TuneOptimization.Diagnostics;

namespace TuneOptimization.ViewModels;

public sealed class HardwareCard
{
    public string Icon { get; init; } = "";
    public string Title { get; init; } = "";
    public string Main { get; init; } = "";
    public string Sub { get; init; } = "";
}

public sealed class HomeViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private int _score;
    private string _scoreLabel = "";
    private string _subtitle = "Analyse en cours…";

    public HomeViewModel(MainViewModel main)
    {
        _main = main;
        Reanalyze = new AsyncCommand(_ => _main.AnalyzeAsync());
        GoTweaks = new RelayCommand(_ => _main.CurrentKey = "tweaks");
        OpenLink = new RelayCommand(p => { if (p is string url && url.Length > 0) Proc.Open(url); });
    }

    public ObservableCollection<HardwareCard> Cards { get; } = new();
    public ObservableCollection<DiagItem> Diagnostics { get; } = new();
    public ObservableCollection<string> ScoreLost { get; } = new();

    public int Score { get => _score; private set => Set(ref _score, value); }
    public string ScoreLabel { get => _scoreLabel; private set => Set(ref _scoreLabel, value); }
    public string Subtitle { get => _subtitle; private set => Set(ref _subtitle, value); }

    public ICommand Reanalyze { get; }
    public ICommand GoTweaks { get; }
    public ICommand OpenLink { get; }

    public void Refresh()
    {
        var s = _main.Sys;
        if (s == null) return;
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        Subtitle = $"{s.Windows.FriendlyName} · analysé le {s.DetectedAt.ToString("d MMMM à HH:mm", fr)}";

        Cards.Clear();
        Cards.Add(new HardwareCard
        {
            Icon = "", Title = "WINDOWS",
            Main = s.Windows.FriendlyName,
            Sub = $"{(s.IsLaptop ? "PC portable" : "PC fixe")}{(s.ModernStandby ? " · Modern Standby" : "")}",
        });
        Cards.Add(new HardwareCard
        {
            Icon = "", Title = "PROCESSEUR",
            Main = s.Cpu.Name,
            Sub = $"{s.Cpu.Cores} cœurs / {s.Cpu.Threads} threads" + (s.Cpu.IsHybrid ? " · hybride (P/E)" : "") + (s.Cpu.IsX3DDualCcd ? " · X3D 2 CCD" : ""),
        });
        var g = s.DedicatedGpu ?? s.Gpus.FirstOrDefault();
        Cards.Add(new HardwareCard
        {
            Icon = "", Title = "CARTE GRAPHIQUE",
            Main = g?.Name ?? "Non détectée",
            Sub = g == null ? "" : $"{g.Family} · pilote du {g.DriverDate?.ToString("d MMM yyyy", fr) ?? "?"} · HAGS {(s.HagsSupported == true ? "supporté" : "non supporté")}",
        });
        Cards.Add(new HardwareCard
        {
            Icon = "", Title = "MÉMOIRE VIVE",
            Main = $"{s.Ram.TotalGb:0} Go {s.Ram.Type} à {s.Ram.ConfiguredSpeed} MHz",
            Sub = (s.Ram.RatedSpeed is { } r && r > s.Ram.ConfiguredSpeed + 150 ? $"XMP/EXPO coupé (kit {r} MHz)" : "Vitesse OK") +
                  $" · {(s.Ram.Channels == "dual" ? "double canal" : s.Ram.Channels == "single" ? "canal simple" : "canaux ?")}",
        });
        Cards.Add(new HardwareCard
        {
            Icon = "", Title = "STOCKAGE",
            Main = string.Join(" + ", s.Disks.Where(d => d.Bus != "USB").Select(d => $"{d.Media} {d.Bus} {d.SizeGb:0} Go")),
            Sub = string.Join(" · ", s.Disks.Where(d => d.Bus != "USB").Select(d => d.Model)),
        });
        var net = s.ActiveEthernet ?? s.ActiveWifi;
        Cards.Add(new HardwareCard
        {
            Icon = "", Title = "RÉSEAU",
            Main = net == null ? "Aucune connexion active" : $"{(net.IsWifi ? "Wi-Fi" : "Ethernet")} · {DiagnosticEngine.FormatSpeed(net.SpeedBps)}",
            Sub = net?.Description ?? "",
        });
        var d0 = s.Displays.FirstOrDefault(d => d.Primary) ?? s.Displays.FirstOrDefault();
        Cards.Add(new HardwareCard
        {
            Icon = "", Title = "ÉCRAN",
            Main = d0 == null ? "Non détecté" : $"{d0.Width}×{d0.Height} à {d0.CurrentHz} Hz",
            Sub = d0 == null ? "" : $"{d0.MonitorName} · max {d0.MaxHz} Hz{(s.Displays.Count > 1 ? $" · {s.Displays.Count} écrans" : "")}",
        });
        Cards.Add(new HardwareCard
        {
            Icon = "", Title = "SÉCURITÉ / ANTI-CHEAT",
            Main = s.Software.AntiCheats.Count > 0 ? string.Join(", ", s.Software.AntiCheats) : "Aucun anti-cheat noyau",
            Sub = $"Secure Boot {(s.Security.SecureBoot == true ? "actif" : s.Security.SecureBoot == false ? "désactivé" : "?")} · TPM {(s.Security.TpmPresent == true ? s.Security.TpmVersion : "?")} · VBS {(s.Security.VbsStatus == 2 ? "actif" : "inactif")}",
        });
        Cards.Add(new HardwareCard
        {
            Icon = "", Title = "CARTE MÈRE",
            Main = $"{s.Board.Manufacturer} {s.Board.Product}",
            Sub = $"BIOS {s.Board.BiosVersion} du {s.Board.BiosDate?.ToString("d MMM yyyy", fr) ?? "?"}",
        });

        Diagnostics.Clear();
        var diags = DiagnosticEngine.Run(s, _main.Bufferbloat);
        foreach (var d in diags.OrderBy(d => d.Status switch { DiagStatus.Bad => 0, DiagStatus.Warning => 1, DiagStatus.Info => 2, DiagStatus.Ok => 3, _ => 4 }))
            Diagnostics.Add(d);

        var (score, lost) = DiagnosticEngine.Score(diags, _main.Tweaks.PendingProvenCount);
        Score = score;
        ScoreLost.Clear();
        foreach (var l in lost) ScoreLost.Add(l);
        ScoreLabel = score >= 85 ? "Ton PC est bien réglé." : score >= 65 ? "Il y a des gains faciles à aller chercher." : "Des réglages importants manquent.";
    }
}
