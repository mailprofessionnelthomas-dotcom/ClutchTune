using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using TuneOptimization.Core;
using TuneOptimization.Diagnostics;
using TuneOptimization.Engine;
using TuneOptimization.Measure;
using TuneOptimization.Tweaks;
using TuneOptimization.Views;

namespace TuneOptimization.ViewModels;

public sealed class DnsRowViewModel
{
    public required DnsResult Result { get; init; }
    public required ICommand ApplyCommand { get; init; }
    public bool IsBest { get; init; }
    public string Name => Result.Name + (Result.IsCurrent ? "  (actuel)" : "") + (IsBest ? "  ★ le plus rapide" : "");
    public string Display => Result.Display;
    public string Servers => string.Join(", ", Result.Servers);
    public bool CanApply => !Result.IsCurrent && Result.Failures < Result.Queries;
}

public sealed class NetworkViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _adapterText = "";
    private string _dnsAdvice = "";
    private string _bufferbloatText = "Pas encore mesuré.";
    private string _pingAdvice = "";

    public NetworkViewModel(MainViewModel main)
    {
        _main = main;
        RunDnsCommand = new AsyncCommand(_ => RunDnsAsync());
        RunPingCommand = new AsyncCommand(_ => RunPingAsync());
        RunBufferbloatCommand = new AsyncCommand(_ => RunBufferbloatAsync());
        RepairCommand = new AsyncCommand(_ => RepairAsync(), _ => Elevation.IsAdmin);
        ResetDnsCommand = new AsyncCommand(_ => ApplyDnsAsync(Array.Empty<string>(), "automatique (box / FAI)"), _ => Elevation.IsAdmin);
    }

    public ObservableCollection<DnsRowViewModel> DnsResults { get; } = new();
    public ObservableCollection<PingStats> Pings { get; } = new();
    public ICommand RunDnsCommand { get; }
    public ICommand RunPingCommand { get; }
    public ICommand RunBufferbloatCommand { get; }
    public ICommand RepairCommand { get; }
    public ICommand ResetDnsCommand { get; }

    public string AdapterText { get => _adapterText; private set => Set(ref _adapterText, value); }
    public string DnsAdvice { get => _dnsAdvice; private set => Set(ref _dnsAdvice, value); }
    public string BufferbloatText { get => _bufferbloatText; private set => Set(ref _bufferbloatText, value); }
    public string PingAdvice { get => _pingAdvice; private set => Set(ref _pingAdvice, value); }

    public void Refresh()
    {
        var a = _main.Sys?.ActiveEthernet ?? _main.Sys?.ActiveWifi;
        AdapterText = a == null
            ? "Aucune connexion réseau active détectée."
            : $"{(a.IsWifi ? "Wi-Fi" : "Ethernet")} « {a.Name} » — {a.Description} — {DiagnosticEngine.FormatSpeed(a.SpeedBps)} — " +
              $"box/passerelle {(a.Gateway.Length > 0 ? a.Gateway : "?")} — DNS actuel {(a.DnsServers.Count > 0 ? string.Join(", ", a.DnsServers) : "?")}";
    }

    private async Task RunDnsAsync()
    {
        var a = _main.Sys?.ActiveEthernet ?? _main.Sys?.ActiveWifi;
        _main.BeginBusy("Test des serveurs DNS", "24 requêtes par serveur…");
        List<DnsResult> results;
        try
        {
            var current = a == null ? new List<string>() : DnsAction.Static(a.Guid).Length > 0 ? DnsAction.Static(a.Guid).ToList() : a.DnsServers;
            results = await DnsBench.RunAsync(DnsBench.Candidates(current, a?.Gateway));
        }
        finally
        {
            _main.EndBusy();
        }

        DnsResults.Clear();
        var best = results.FirstOrDefault(r => r.Failures < r.Queries);
        foreach (var r in results)
        {
            var captured = r;
            DnsResults.Add(new DnsRowViewModel
            {
                Result = r,
                IsBest = r == best,
                ApplyCommand = new AsyncCommand(_ => ApplyDnsAsync(captured.Servers, captured.Name), _ => Elevation.IsAdmin),
            });
        }

        var cur = results.FirstOrDefault(r => r.IsCurrent);
        DnsAdvice = best == null
            ? "Aucun serveur n'a répondu : vérifie ta connexion."
            : cur == null || best == cur
                ? "Ton DNS actuel est déjà le plus rapide (ou aucun n'est nettement meilleur) : rien à changer."
                : cur.MedianMs - best.MedianMs < 10
                    ? $"{best.Name} est un peu plus rapide ({cur.MedianMs - best.MedianMs:0.0} ms), mais moins de 10 ms d'écart : ça ne se sentira pas. Garde l'actuel."
                    : $"{best.Name} répond {cur.MedianMs - best.MedianMs:0} ms plus vite que ton DNS actuel. Ça accélère l'ouverture des sites et la connexion aux launchers, PAS ton ping en jeu.";
    }

    private async Task ApplyDnsAsync(string[] servers, string label)
    {
        var a = _main.Sys?.ActiveEthernet ?? _main.Sys?.ActiveWifi;
        var ctx = _main.Ctx;
        if (a == null || ctx == null) return;
        if (!MainViewModel.Confirm($"Mettre le DNS « {label} » sur la carte « {a.Name} » ?\n\nAnnulable à tout moment (onglet Annuler, catégorie Réseau).")) return;
        var tweak = Tweaks.Catalog.DnsTweak(a, servers, label);
        _main.BeginBusy("Changement de DNS", "Point de restauration…");
        ApplyReport report;
        try
        {
            var progress = _main.StepProgress;
            var dispatcher = Application.Current.Dispatcher;
            report = await Task.Run(() => TweakEngine.Apply(new[] { tweak }, ctx, "DNS", progress, () => false, true, false,
                message => dispatcher.Invoke(() => MainViewModel.Confirm($"{message}\n\nContinuer quand même ?"))));
        }
        finally
        {
            _main.EndBusy();
        }

        if (!report.Aborted) new RecapWindow(report) { Owner = Application.Current.MainWindow }.ShowDialog();
        _main.Undo.Refresh();
        await RunDnsAsync();
    }

    private async Task RunPingAsync()
    {
        var a = _main.Sys?.ActiveEthernet ?? _main.Sys?.ActiveWifi;
        _main.BeginBusy("Ping, jitter et perte", "Récupération des relais Valve en Europe…");
        List<PingStats> stats;
        try
        {
            var relays = await SdrRelays.EuropeAsync(8);
            var targets = SdrRelays.Standard(a?.Gateway).Concat(relays).ToList();
            _main.BeginBusy("Ping, jitter et perte", $"100 pings vers {targets.Count} cibles en parallèle…");
            stats = (await Task.WhenAll(targets.Select(t => PingTester.RunAsync(t, 100, 50)))).ToList();
        }
        finally
        {
            _main.EndBusy();
        }

        Pings.Clear();
        foreach (var s in stats) Pings.Add(s);
        var valve = stats.Where(s => s.Target.StartsWith("Valve", StringComparison.Ordinal) && s.Measurable).OrderBy(s => s.AvgMs).FirstOrDefault();
        var box = stats.FirstOrDefault(s => s.Target.StartsWith("Ta box", StringComparison.Ordinal));
        var lossy = stats.Where(s => s.Measurable && s.LossPct >= 1).ToList();
        PingAdvice = (valve != null ? $"Serveur Valve le plus proche : {valve.Target} à {valve.AvgMs:0} ms. " : "") +
                     (box is { Measurable: true } && box.JitterMs > 3 ? $"Jitter de {box.JitterMs:0.0} ms vers ta box : c'est ta connexion locale (Wi-Fi, câble, CPL) qui fluctue. " : "") +
                     (lossy.Count > 0 ? $"Pertes de paquets vers : {string.Join(", ", lossy.Select(l => l.Target))}." : "Aucune perte de paquets.");
    }

    private async Task RunBufferbloatAsync()
    {
        _main.BeginBusy("Test de bufferbloat", "Ping au repos…");
        BufferbloatSummary bb;
        try
        {
            bb = await BufferbloatTest.RunAsync(_main.TextProgress);
        }
        finally
        {
            _main.EndBusy();
        }

        _main.Bufferbloat = bb;
        BufferbloatText = bb.Grade == "?"
            ? "Test impossible (téléchargement de test bloqué ou ping filtré)."
            : $"Note {bb.Grade} : {bb.IdleMs:0} ms au repos → {bb.LoadedMs:0} ms pendant un téléchargement à {bb.DownloadMbps:0} Mbit/s. " +
              (bb.Grade is "A+" or "A"
                  ? "Ta box gère bien la charge."
                  : "Ton ping monte quand la ligne est chargée : active la QoS / SQM de ta box si elle existe (c'est là que ça se règle, pas dans Windows).");
        _main.Home.Refresh();
    }

    private async Task RepairAsync()
    {
        if (!MainViewModel.Confirm("Réparer le réseau ?\n\nVide le cache DNS, réinitialise Winsock et la pile IP, puis redemande une adresse IP. " +
                                   "La connexion sera coupée quelques secondes, et un redémarrage sera nécessaire pour finir.")) return;
        _main.BeginBusy("Réparation du réseau", "En cours…");
        List<string> lines;
        try
        {
            lines = await Task.Run(NetworkRepair.Run);
        }
        finally
        {
            _main.EndBusy();
        }

        MainViewModel.Info(string.Join("\n", lines), "Réparer le réseau");
    }
}
