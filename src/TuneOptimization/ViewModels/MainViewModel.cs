using System.Windows;
using System.Windows.Input;
using TuneOptimization.Core;
using TuneOptimization.Detection;
using TuneOptimization.Diagnostics;
using TuneOptimization.Tweaks;

namespace TuneOptimization.ViewModels;

public sealed class MainViewModel : ObservableObject
{
    private string _currentKey = "home";
    private object _currentPage;
    private bool _isBusy;
    private string _busyTitle = "";
    private string _busyText = "";
    private double _busyPercent;
    private bool _busyIndeterminate = true;

    public MainViewModel()
    {
        Home = new HomeViewModel(this);
        Tweaks = new TweaksViewModel(this);
        Network = new NetworkViewModel(this);
        Measures = new MeasureViewModel(this);
        Undo = new UndoViewModel(this);
        _currentPage = Home;
        NavigateCommand = new RelayCommand(p => CurrentKey = p?.ToString() ?? "home");
    }

    public SystemInfo? Sys { get; private set; }
    public UserChoices Choices { get; } = new();
    public TweakContext? Ctx { get; private set; }
    public List<Tweak> Catalog { get; private set; } = new();
    public BufferbloatSummary? Bufferbloat { get; set; }

    public HomeViewModel Home { get; }
    public TweaksViewModel Tweaks { get; }
    public NetworkViewModel Network { get; }
    public MeasureViewModel Measures { get; }
    public UndoViewModel Undo { get; }

    public ICommand NavigateCommand { get; }

    public string VersionLabel => $"v{AppInfo.Version} · Windows 11";
    public bool IsAdmin => Elevation.IsAdmin;
    public string AdminLabel => IsAdmin ? "Droits admin : oui" : "Lecture seule (pas admin)";
    public string WindowsLabel => Sys?.Windows.FriendlyName ?? "";

    public string CurrentKey
    {
        get => _currentKey;
        set
        {
            if (!Set(ref _currentKey, value)) return;
            CurrentPage = value switch
            {
                "tweaks" => Tweaks,
                "network" => Network,
                "measures" => Measures,
                "undo" => Undo,
                _ => Home,
            };
            if (value == "undo") Undo.Refresh();
        }
    }

    public object CurrentPage
    {
        get => _currentPage;
        private set => Set(ref _currentPage, value);
    }

    // ------------------------------------------------------------ Overlay « occupé »
    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }
    public string BusyTitle { get => _busyTitle; private set => Set(ref _busyTitle, value); }
    public string BusyText { get => _busyText; private set => Set(ref _busyText, value); }
    public double BusyPercent { get => _busyPercent; private set => Set(ref _busyPercent, value); }
    public bool BusyIndeterminate { get => _busyIndeterminate; private set => Set(ref _busyIndeterminate, value); }

    public void BeginBusy(string title, string text = "")
    {
        BusyTitle = title;
        BusyText = text;
        BusyPercent = 0;
        BusyIndeterminate = true;
        IsBusy = true;
    }

    public void EndBusy() => IsBusy = false;

    public IProgress<string> TextProgress => new Progress<string>(t => BusyText = t);

    public IProgress<Engine.Progress> StepProgress => new Progress<Engine.Progress>(p =>
    {
        BusyText = p.Current;
        BusyIndeterminate = p.Total == 0;
        BusyPercent = p.Total == 0 ? 0 : 100.0 * p.Done / p.Total;
    });

    // ------------------------------------------------------------ Analyse
    public async Task AnalyzeAsync()
    {
        BeginBusy("Analyse du PC", "Détection du matériel…");
        try
        {
            var progress = TextProgress;
            var sys = await Task.Run(() => SystemDetector.Detect(progress));
            Sys = sys;
            AppxCache.Seed(sys.Software.Appx);
            Ctx = new TweakContext { Sys = sys, Choices = Choices };
            Catalog = Tweaks_Catalog.Build(Ctx);
            OnPropertyChanged(nameof(WindowsLabel));
            BusyText = "Lecture de l'état actuel de chaque optimisation…";
            await Tweaks.LoadAsync();
            Home.Refresh();
            Network.Refresh();
            Undo.Refresh();
        }
        finally
        {
            EndBusy();
        }
    }

    public static bool Confirm(string text, string title = "TuneOptimization") =>
        MessageBox.Show(text, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public static void Info(string text, string title = "TuneOptimization") =>
        MessageBox.Show(text, title, MessageBoxButton.OK, MessageBoxImage.Information);
}

/// <summary>Alias pour éviter le conflit de nom entre la propriété Catalog et la classe statique.</summary>
internal static class Tweaks_Catalog
{
    public static List<Tweak> Build(TweakContext ctx) => TuneOptimization.Tweaks.Catalog.Build(ctx);
}
