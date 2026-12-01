using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using TuneOptimization.Core;
using TuneOptimization.Engine;
using TuneOptimization.Tweaks;
using TuneOptimization.Views;

namespace TuneOptimization.ViewModels;

public sealed class TweakItemViewModel : ObservableObject
{
    private readonly TweaksViewModel _owner;
    private bool _isChecked;
    private bool _canCheck = true;
    private bool _isApplied;
    private bool _visible = true;
    private string _stateLabel = "";
    private string _stateKind = "pending";

    public TweakItemViewModel(Tweak tweak, TweaksViewModel owner)
    {
        Tweak = tweak;
        _owner = owner;
    }

    public Tweak Tweak { get; }
    public string Id => Tweak.Id.StartsWith("RUN:", StringComparison.Ordinal) || Tweak.Id.StartsWith("APP:", StringComparison.Ordinal) ? "" : Tweak.Id;
    public string Title => Tweak.Title;
    public string Description => Tweak.Description;
    public string Gain => Tweak.Gain;
    public string? Warning => Tweak.Reversible ? Tweak.Warning : $"Non réversible. {Tweak.Warning}".Trim();
    public Level Level => Tweak.Level;
    public string LevelLabel => Labels.Of(Tweak.Level);
    public string ProfilesLabel => Labels.Of(Tweak.Profiles);
    public Applicability Applicability { get; set; } = Applicability.Yes;
    public string? NotByDefaultReason { get; set; }

    public bool IsChecked
    {
        get => _isChecked;
        set
        {
            if (Set(ref _isChecked, value)) _owner.OnSelectionChanged(this);
        }
    }

    public bool CanCheck { get => _canCheck; set => Set(ref _canCheck, value); }
    public bool IsApplied { get => _isApplied; set => Set(ref _isApplied, value); }
    public bool Visible { get => _visible; set => Set(ref _visible, value); }
    public string StateLabel { get => _stateLabel; set => Set(ref _stateLabel, value); }
    public string StateKind { get => _stateKind; set => Set(ref _stateKind, value); }

    /// <summary>Coche sans déclencher le passage en profil « Perso ».</summary>
    public void SetCheckedSilently(bool value)
    {
        _isChecked = value;
        OnPropertyChanged(nameof(IsChecked));
    }

    public void UpdateState()
    {
        CanCheck = Applicability.IsApplicable;
        if (!CanCheck) SetCheckedSilently(false);
        (StateKind, StateLabel) = Applicability.State switch
        {
            ApplyState.NotApplicable => ("na", $"Ne concerne pas ce PC : {Applicability.Reason}"),
            ApplyState.Locked => ("lock", $"🔒 {Applicability.Reason}"),
            _ when IsApplied => ("ok", "✔ Déjà en place sur ce PC"),
            _ when NotByDefaultReason != null => ("off", $"Pas coché par défaut : {NotByDefaultReason}"),
            _ => ("pending", Tweak.NeedsReboot ? "À appliquer (redémarrage nécessaire)" : "À appliquer"),
        };
    }
}

public sealed class CategoryGroupViewModel : ObservableObject
{
    private bool _isExpanded;
    private string _counts = "";

    public CategoryGroupViewModel(Category category) => Category = category;

    public Category Category { get; }
    public string Label => Labels.Of(Category);
    public ObservableCollection<TweakItemViewModel> Items { get; } = new();
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }
    public string Counts { get => _counts; set => Set(ref _counts, value); }

    public void UpdateCounts()
    {
        var applicable = Items.Count(i => i.Applicability.IsApplicable);
        var applied = Items.Count(i => i.IsApplied);
        var checkedCount = Items.Count(i => i.IsChecked);
        Counts = $"{checkedCount} cochée(s) · {applied} déjà en place · {Items.Count - applicable} hors sujet";
    }
}

public sealed class TweaksViewModel : ObservableObject
{
    private static readonly Category[] Order =
    {
        Category.Gaming, Category.Startup, Category.Network, Category.Services, Category.Bloatware, Category.Privacy,
        Category.Repair, Category.Cleanup, Category.WindowsUpdate, Category.Security,
    };

    private readonly MainViewModel _main;
    private string _profile = "Gaming";
    private bool _hideNotApplicable;
    private string _selectionSummary = "";
    private bool _suppressProfileSwitch;

    public TweaksViewModel(MainViewModel main)
    {
        _main = main;
        PreviewCommand = new AsyncCommand(_ => PreviewAsync(), _ => Selected().Count > 0);
        ApplyCommand = new AsyncCommand(_ => ApplyAsync(), _ => Selected().Count > 0 && Elevation.IsAdmin);
    }

    public ObservableCollection<CategoryGroupViewModel> Groups { get; } = new();
    public ICommand PreviewCommand { get; }
    public ICommand ApplyCommand { get; }
    public int[] PauseOptions { get; } = { 1, 2, 3, 4, 5 };

    public string Profile
    {
        get => _profile;
        set
        {
            if (!Set(ref _profile, value)) return;
            OnPropertyChanged(nameof(ProfileDescription));
            if (value != "Perso") ApplyProfile();
        }
    }

    public string ProfileDescription => _profile switch
    {
        "Sûr" => "Sûr : uniquement ce qui ne peut rien casser (confidentialité, Game DVR, réglages réseau standard, nettoyage simple).",
        "Gaming" => "Gaming (recommandé) : tout ce qui a un gain prouvé pour jouer, sans toucher à la sécurité ni à ce que tu utilises.",
        "Agressif" => "Agressif : ajoute les gains marginaux (services, réglages réseau poussés, effets visuels). Les ⚠️ restent décochés.",
        _ => "Perso : tu coches toi-même. Les ⚠️ ne sont jamais cochés automatiquement.",
    };

    public bool NoXbox
    {
        get => _main.Choices.NoXbox;
        set
        {
            if (_main.Choices.NoXbox == value) return;
            _main.Choices.NoXbox = value;
            OnPropertyChanged();
            _ = ReevaluateAsync();
        }
    }

    public bool NoBluetooth
    {
        get => _main.Choices.NoBluetooth;
        set
        {
            if (_main.Choices.NoBluetooth == value) return;
            _main.Choices.NoBluetooth = value;
            OnPropertyChanged();
            _ = ReevaluateAsync();
        }
    }

    public int PauseWeeks
    {
        get => _main.Choices.PauseWeeks;
        set
        {
            _main.Choices.PauseWeeks = value;
            OnPropertyChanged();
        }
    }

    public bool HideNotApplicable
    {
        get => _hideNotApplicable;
        set
        {
            if (Set(ref _hideNotApplicable, value)) UpdateVisibility();
        }
    }

    public string SelectionSummary { get => _selectionSummary; private set => Set(ref _selectionSummary, value); }

    public int PendingProvenCount => Groups.SelectMany(g => g.Items)
        .Count(i => i.Level == Level.Proven && i.Applicability.IsApplicable && !i.IsApplied && i.Tweak.Profiles.HasFlag(ProfileSet.Gaming) && i.NotByDefaultReason == null);

    public List<Tweak> Selected() => Groups.SelectMany(g => g.Items).Where(i => i.IsChecked && i.CanCheck).Select(i => i.Tweak).ToList();

    public async Task LoadAsync()
    {
        var ctx = _main.Ctx;
        if (ctx == null) return;
        var items = _main.Catalog.Select(t => new TweakItemViewModel(t, this)).ToList();
        await Task.Run(() =>
        {
            Parallel.ForEach(items, new ParallelOptions { MaxDegreeOfParallelism = 4 }, item =>
            {
                item.Applicability = SafeWhen(item.Tweak, ctx);
                item.NotByDefaultReason = item.Tweak.NotByDefault?.Invoke(ctx);
                item.IsApplied = item.Applicability.IsApplicable && TweakEngine.IsFullyApplied(item.Tweak, ctx);
            });
        });

        Groups.Clear();
        foreach (var cat in Order)
        {
            var group = new CategoryGroupViewModel(cat) { IsExpanded = cat is Category.Gaming or Category.Startup or Category.Network };
            foreach (var item in items.Where(i => i.Tweak.Category == cat))
            {
                item.UpdateState();
                group.Items.Add(item);
            }

            if (group.Items.Count > 0) Groups.Add(group);
        }

        ApplyProfile();
        UpdateVisibility();
    }

    private async Task ReevaluateAsync()
    {
        var ctx = _main.Ctx;
        if (ctx == null) return;
        var items = Groups.SelectMany(g => g.Items).ToList();
        await Task.Run(() =>
        {
            foreach (var item in items)
            {
                item.Applicability = SafeWhen(item.Tweak, ctx);
                item.NotByDefaultReason = item.Tweak.NotByDefault?.Invoke(ctx);
            }
        });
        foreach (var item in items) item.UpdateState();
        if (_profile != "Perso") ApplyProfile();
        UpdateVisibility();
    }

    private static Applicability SafeWhen(Tweak t, TweakContext ctx)
    {
        try
        {
            return t.When(ctx);
        }
        catch (Exception ex)
        {
            Log.Error($"{t.Id} applicabilité", ex);
            return Applicability.No("Vérification impossible.");
        }
    }

    private void ApplyProfile()
    {
        var flag = _profile switch
        {
            "Sûr" => ProfileSet.Sur,
            "Agressif" => ProfileSet.Agressif,
            _ => ProfileSet.Gaming,
        };
        _suppressProfileSwitch = true;
        foreach (var item in Groups.SelectMany(g => g.Items))
        {
            item.SetCheckedSilently(item.CanCheck && !item.IsApplied && item.Tweak.Level != Level.Risky &&
                                    item.Tweak.Profiles.HasFlag(flag) && item.NotByDefaultReason == null);
        }

        _suppressProfileSwitch = false;
        RefreshSummary();
    }

    public void OnSelectionChanged(TweakItemViewModel item)
    {
        if (!_suppressProfileSwitch && _profile != "Perso")
        {
            _profile = "Perso";
            OnPropertyChanged(nameof(Profile));
            OnPropertyChanged(nameof(ProfileDescription));
        }

        if (item.IsChecked && item.Tweak.Level == Level.Risky && !_suppressProfileSwitch)
        {
            var ok = MainViewModel.Confirm($"⚠️ « {item.Title} » est classé RISQUÉ.\n\n{item.Gain}\n\n{item.Warning}\n\nTu confirmes vouloir le cocher ?", "Optimisation risquée");
            if (!ok) item.SetCheckedSilently(false);
        }

        RefreshSummary();
    }

    private void RefreshSummary()
    {
        foreach (var g in Groups) g.UpdateCounts();
        var selected = Groups.SelectMany(g => g.Items).Where(i => i.IsChecked).ToList();
        SelectionSummary = selected.Count == 0
            ? "Rien de coché."
            : $"{selected.Count} optimisation(s) cochée(s) · {selected.Count(i => i.Level == Level.Proven)} à gain prouvé" +
              (selected.Any(i => !i.Tweak.Reversible) ? " · contient du nettoyage non réversible" : "") +
              (selected.Any(i => i.Tweak.NeedsReboot) ? " · redémarrage nécessaire" : "");
        OnPropertyChanged(nameof(PendingProvenCount));
    }

    private void UpdateVisibility()
    {
        foreach (var item in Groups.SelectMany(g => g.Items))
            item.Visible = !_hideNotApplicable || item.Applicability.IsApplicable;
    }

    // ------------------------------------------------------------ Aperçu et application
    private async Task PreviewAsync()
    {
        var ctx = _main.Ctx;
        if (ctx == null) return;
        var selected = Selected();
        _main.BeginBusy("Aperçu", "Lecture de l'état actuel…");
        List<PreviewItem> preview;
        try
        {
            var progress = _main.StepProgress;
            preview = await Task.Run(() => TweakEngine.Preview(selected, ctx, progress));
        }
        finally
        {
            _main.EndBusy();
        }

        var window = new PreviewWindow(preview) { Owner = Application.Current.MainWindow };
        if (window.ShowDialog() == true) await ApplyAsync(skipConfirm: true);
    }

    private async Task ApplyAsync(bool skipConfirm = false)
    {
        var ctx = _main.Ctx;
        if (ctx == null) return;
        if (!Elevation.IsAdmin)
        {
            MainViewModel.Info("TuneOptimization a besoin des droits administrateur pour modifier Windows. Relance-le avec un clic droit → « Exécuter en tant qu'administrateur ».");
            return;
        }

        var selected = Selected();
        if (selected.Count == 0) return;
        if (!skipConfirm && !MainViewModel.Confirm(
                $"{selected.Count} optimisation(s) vont être appliquées.\n\n" +
                "Avant toute modification : point de restauration système + sauvegarde de l'état d'origine de chaque élément.\n" +
                "Tu pourras tout annuler en un clic (onglet « Annuler »).\n\nContinuer ?"))
            return;

        _main.BeginBusy("Application des optimisations", "Création du point de restauration…");
        ApplyReport report;
        try
        {
            var progress = _main.StepProgress;
            var profile = _profile;
            var dispatcher = Application.Current.Dispatcher;
            report = await Task.Run(() => TweakEngine.Apply(selected, ctx, profile, progress,
                askEnableRestore: () => dispatcher.Invoke(() => MainViewModel.Confirm(
                    "La protection du système (points de restauration) est désactivée sur le disque Windows.\n\n" +
                    "L'activer pour pouvoir créer un point de restauration ? (recommandé)")),
                createRestorePoint: true,
                skipNetworkRestart: false,
                continueWithoutRestorePoint: message => dispatcher.Invoke(() => MainViewModel.Confirm(
                    $"{message}\n\nContinuer quand même ? La sauvegarde TuneOptimization permet aussi de tout annuler."))));
        }
        finally
        {
            _main.EndBusy();
        }

        if (report.Aborted)
        {
            MainViewModel.Info("Rien n'a été modifié.");
            return;
        }

        new RecapWindow(report) { Owner = Application.Current.MainWindow }.ShowDialog();
        await _main.AnalyzeAsync();
    }
}
