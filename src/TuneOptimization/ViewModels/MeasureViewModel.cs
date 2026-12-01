using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using TuneOptimization.Core;
using TuneOptimization.Measure;
using Microsoft.Win32;

namespace TuneOptimization.ViewModels;

public sealed class MeasureViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private MeasureData _data;
    private string _beforeText = "Pas encore mesuré.";
    private string _afterText = "Pas encore mesuré.";
    private string _presentMonPath = "";
    private string _processName = "cs2.exe";
    private int _duration = 60;
    private bool _labelBefore = true;
    private string _verdict = "";

    public MeasureViewModel(MainViewModel main)
    {
        _main = main;
        _data = MeasureStore.Load();
        var pathFile = Path.Combine(AppPaths.Measures, "presentmon-chemin.txt");
        if (File.Exists(pathFile)) _presentMonPath = File.ReadAllText(pathFile).Trim();
        MeasureBeforeCommand = new AsyncCommand(_ => MeasureAsync("avant"));
        MeasureAfterCommand = new AsyncCommand(_ => MeasureAsync("après"));
        BrowseCommand = new RelayCommand(_ => Browse());
        OpenPresentMonPageCommand = new RelayCommand(_ => Proc.Open(PresentMonRunner.OfficialPage));
        CaptureCommand = new AsyncCommand(_ => CaptureAsync(), _ => File.Exists(PresentMonPath));
        ClearCommand = new RelayCommand(_ => Clear());
        Recompute();
    }

    public ObservableCollection<Comparison.Row> Rows { get; } = new();
    public ObservableCollection<FpsCapture> Captures { get; } = new();
    public int[] Durations { get; } = { 30, 60, 120, 180 };

    public ICommand MeasureBeforeCommand { get; }
    public ICommand MeasureAfterCommand { get; }
    public ICommand BrowseCommand { get; }
    public ICommand OpenPresentMonPageCommand { get; }
    public ICommand CaptureCommand { get; }
    public ICommand ClearCommand { get; }

    public string BeforeText { get => _beforeText; private set => Set(ref _beforeText, value); }
    public string AfterText { get => _afterText; private set => Set(ref _afterText, value); }
    public string Verdict { get => _verdict; private set => Set(ref _verdict, value); }

    public string PresentMonPath
    {
        get => _presentMonPath;
        set
        {
            if (!Set(ref _presentMonPath, value)) return;
            try
            {
                File.WriteAllText(Path.Combine(AppPaths.Measures, "presentmon-chemin.txt"), value);
            }
            catch (Exception ex)
            {
                Log.Warn($"Chemin PresentMon non enregistré : {ex.Message}");
            }
        }
    }

    public string ProcessName { get => _processName; set => Set(ref _processName, value); }
    public int Duration { get => _duration; set => Set(ref _duration, value); }
    public bool LabelBefore { get => _labelBefore; set => Set(ref _labelBefore, value); }

    private async Task MeasureAsync(string label)
    {
        var a = _main.Sys?.ActiveEthernet ?? _main.Sys?.ActiveWifi;
        _main.BeginBusy($"Mesure « {label} »", "Ferme tes jeux et applis lourdes : mesure au repos dans 5 secondes…");
        try
        {
            var snap = await SystemMeter.MeasureAsync(label, 5, 10);
            _main.BeginBusy($"Mesure « {label} »", "Ping, jitter et perte (box, Cloudflare, Google, Quad9, relais Valve)…");
            var relays = await SdrRelays.EuropeAsync(3);
            var targets = SdrRelays.Standard(a?.Gateway).Concat(relays).ToList();
            snap.Pings = (await Task.WhenAll(targets.Select(t => PingTester.RunAsync(t, 50, 50)))).ToList();
            _data.Snapshots.Add(snap);
            MeasureStore.Save(_data);
        }
        finally
        {
            _main.EndBusy();
        }

        Recompute();
    }

    private void Browse()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choisis PresentMon.exe (téléchargé sur la page officielle d'Intel)",
            Filter = "PresentMon (*.exe)|*.exe",
        };
        if (dlg.ShowDialog() == true) PresentMonPath = dlg.FileName;
    }

    private async Task CaptureAsync()
    {
        var label = LabelBefore ? "avant" : "après";
        _main.BeginBusy($"Capture FPS « {label} »", $"Lance ta partie : capture de {Duration} s sur {ProcessName}…");
        try
        {
            var capture = await PresentMonRunner.CaptureAsync(PresentMonPath, ProcessName, Duration, label, _main.TextProgress);
            _data.Fps.Add(capture);
            MeasureStore.Save(_data);
        }
        finally
        {
            _main.EndBusy();
        }

        Recompute();
    }

    private void Clear()
    {
        if (!MainViewModel.Confirm("Effacer toutes les mesures enregistrées ?")) return;
        _data = new MeasureData();
        MeasureStore.Save(_data);
        Recompute();
    }

    private static string Describe(Snapshot? s)
    {
        if (s == null) return "Pas encore mesuré.";
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var valve = s.Pings.Where(p => p.Target.StartsWith("Valve", StringComparison.Ordinal) && p.Measurable).OrderBy(p => p.AvgMs).FirstOrDefault();
        return $"{s.Time.ToString("d MMM HH:mm", fr)} — RAM {s.RamUsedMb:0} Mo / {s.RamTotalMb:0} Mo, {s.Processes} processus, " +
               $"{s.RunningServices} services, {s.StartupItems} au démarrage" + (valve != null ? $", {valve.Target} {valve.AvgMs:0} ms" : "");
    }

    private void Recompute()
    {
        var before = _data.Snapshots.LastOrDefault(s => s.Label == "avant");
        var after = _data.Snapshots.LastOrDefault(s => s.Label == "après");
        var fpsBefore = _data.Fps.LastOrDefault(f => f.Label == "avant");
        var fpsAfter = _data.Fps.LastOrDefault(f => f.Label == "après");
        BeforeText = Describe(before);
        AfterText = Describe(after);
        Rows.Clear();
        foreach (var r in Comparison.Compare(before, after, fpsBefore, fpsAfter)) Rows.Add(r);
        Captures.Clear();
        foreach (var c in _data.Fps.AsEnumerable().Reverse()) Captures.Add(c);

        if (Rows.Count == 0)
        {
            Verdict = "Fais une mesure « avant », applique tes optimisations, redémarre, puis fais la mesure « après ».";
            return;
        }

        var better = Rows.Count(r => r.Verdict.StartsWith("Mieux", StringComparison.Ordinal));
        var worse = Rows.Count(r => r.Verdict.StartsWith("Moins", StringComparison.Ordinal));
        var none = Rows.Count - better - worse;
        Verdict = $"{better} amélioration(s) mesurable(s), {worse} dégradation(s), {none} sans effet mesurable. " +
                  (better == 0 ? "Franchement : ces optimisations n'ont rien changé de mesurable sur ce PC. " : "") +
                  (fpsBefore == null || fpsAfter == null ? "Pour juger les FPS, fais aussi une capture PresentMon avant et après." : "");
    }
}
