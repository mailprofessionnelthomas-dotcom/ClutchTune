using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using TuneOptimization.Core;
using TuneOptimization.Engine;
using TuneOptimization.Tweaks;

namespace TuneOptimization.ViewModels;

public sealed class SessionRow
{
    public string Date { get; init; } = "";
    public string Profile { get; init; } = "";
    public string Changes { get; init; } = "";
    public string RestorePoint { get; init; } = "";
}

public sealed class CategoryUndoRow
{
    public required string Label { get; init; }
    public required int Count { get; init; }
    public required ICommand UndoCommand { get; init; }
    public string CountText => $"{Count} modification(s) annulable(s)";
}

public sealed class UndoViewModel : ObservableObject
{
    private readonly MainViewModel _main;
    private string _logText = "";
    private string _summary = "";

    public UndoViewModel(MainViewModel main)
    {
        _main = main;
        UndoAllCommand = new AsyncCommand(_ => UndoAsync(null), _ => Elevation.IsAdmin && Categories.Count > 0);
        OpenBackupsCommand = new RelayCommand(_ => Proc.Open(AppPaths.Backups));
        OpenLogCommand = new RelayCommand(_ => Proc.Open(Log.FilePath));
        RefreshCommand = new RelayCommand(_ => Refresh());
    }

    public ObservableCollection<SessionRow> Sessions { get; } = new();
    public ObservableCollection<CategoryUndoRow> Categories { get; } = new();
    public ICommand UndoAllCommand { get; }
    public ICommand OpenBackupsCommand { get; }
    public ICommand OpenLogCommand { get; }
    public ICommand RefreshCommand { get; }
    public string BackupsPath => AppPaths.Backups;
    public bool HasCategories => Categories.Count > 0;
    public string LogText { get => _logText; private set => Set(ref _logText, value); }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }

    public void Refresh()
    {
        var fr = CultureInfo.GetCultureInfo("fr-FR");
        var sessions = BackupStore.LoadAll();
        Sessions.Clear();
        foreach (var s in sessions.AsEnumerable().Reverse())
        {
            var records = s.Entries.SelectMany(e => e.Records).ToList();
            var pending = records.Count(r => !r.Restored && r.Reversible);
            Sessions.Add(new SessionRow
            {
                Date = s.CreatedAt.ToString("d MMM yyyy à HH:mm", fr),
                Profile = s.Profile,
                Changes = $"{records.Count} modification(s), {pending} encore active(s)",
                RestorePoint = s.RestorePoint ? "Point de restauration : oui" : "Point de restauration : non",
            });
        }

        Categories.Clear();
        foreach (var (cat, count) in TweakEngine.PendingByCategory().OrderBy(kv => kv.Key))
        {
            var c = cat;
            Categories.Add(new CategoryUndoRow
            {
                Label = Labels.Of(c),
                Count = count,
                UndoCommand = new AsyncCommand(_ => UndoAsync(c), _ => Elevation.IsAdmin),
            });
        }

        OnPropertyChanged(nameof(HasCategories));
        var total = Categories.Sum(c => c.Count);
        Summary = total == 0
            ? "Aucune modification TuneOptimization active : Windows est dans son état d'avant (pour ce que TuneOptimization a touché)."
            : $"{total} modification(s) TuneOptimization active(s). « Tout annuler » remet exactement l'état sauvegardé avant chaque modification.";
        LogText = string.Join(Environment.NewLine, Log.RecentLines.TakeLast(400));
    }

    private async Task UndoAsync(Category? category)
    {
        var what = category == null ? "TOUTES les modifications de TuneOptimization" : $"les modifications de la catégorie « {Labels.Of(category.Value)} »";
        if (!MainViewModel.Confirm($"Annuler {what} ?\n\nChaque élément revient à l'état sauvegardé avant sa modification " +
                                   "(les applis supprimées sont réinstallées depuis le Microsoft Store). Le nettoyage de fichiers, lui, ne peut pas être annulé.")) return;
        _main.BeginBusy("Annulation", "Remise en état…");
        UndoReport report;
        try
        {
            var progress = _main.StepProgress;
            report = await Task.Run(() => TweakEngine.Undo(e => category == null || e.CategoryEnum == category, progress));
        }
        finally
        {
            _main.EndBusy();
        }

        var text = $"{report.Restored} élément(s) remis comme avant, {report.Failed} échec(s), {report.NotReversible} non réversible(s) (nettoyage).";
        if (report.Details.Count > 0) text += "\n\n" + string.Join("\n", report.Details.Take(15));
        if (report.RebootNeeded) text += "\n\nRedémarre le PC pour que tout soit pris en compte.";
        MainViewModel.Info(text, "Annulation terminée");
        await _main.AnalyzeAsync();
        Refresh();
    }
}
