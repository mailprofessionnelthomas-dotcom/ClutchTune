using System.Windows;
using TuneOptimization.Core;
using TuneOptimization.Engine;
using TuneOptimization.Tweaks;

namespace TuneOptimization.Views;

public sealed class PreviewLineRow
{
    public string Marker { get; init; } = "";
    public string Text { get; init; } = "";
    public string Current { get; init; } = "";
}

public sealed class PreviewRow
{
    public string Title { get; init; } = "";
    public string Category { get; init; } = "";
    public string Status { get; init; } = "";
    public string StatusKind { get; init; } = "";
    public List<PreviewLineRow> Lines { get; init; } = new();
}

public partial class PreviewWindow : Window
{
    public PreviewWindow(IReadOnlyList<PreviewItem> preview)
    {
        InitializeComponent();
        var rows = preview.Select(p => new PreviewRow
        {
            Title = p.Tweak.Title,
            Category = Labels.Of(p.Tweak.Category),
            Status = !p.Applicability.IsApplicable
                ? $"Ignoré : {p.Applicability.Reason}"
                : p.NothingToDo
                    ? "Déjà en place : rien ne sera modifié."
                    : (p.Tweak.Reversible ? "Sera modifié (sauvegardé avant, annulable)." : "Sera exécuté : NON réversible (nettoyage).") +
                      (p.Tweak.NeedsReboot ? " Redémarrage nécessaire." : ""),
            StatusKind = !p.Applicability.IsApplicable ? "na" : p.NothingToDo ? "ok" : p.Tweak.Reversible ? "pending" : "lock",
            Lines = p.Lines.Select(l => new PreviewLineRow
            {
                Marker = l.AlreadyOk ? "=  " : "→  ",
                Text = l.Text,
                Current = string.IsNullOrEmpty(l.Current) || l.AlreadyOk ? "" : $"   (actuel : {l.Current})",
            }).ToList(),
        })
        .OrderBy(r => r.StatusKind == "na" ? 2 : r.StatusKind == "ok" ? 1 : 0)
        .ToList();

        Items.ItemsSource = rows;
        var changes = preview.Where(p => p.Applicability.IsApplicable && !p.NothingToDo).ToList();
        var lines = changes.Sum(p => p.Lines.Count(l => !l.AlreadyOk));
        SummaryText.Text = $"{changes.Count} optimisation(s) vont modifier {lines} élément(s). " +
                           $"{preview.Count(p => p.Applicability.IsApplicable && p.NothingToDo)} déjà en place, " +
                           $"{preview.Count(p => !p.Applicability.IsApplicable)} ignorée(s). " +
                           "Avant de modifier quoi que ce soit : point de restauration + sauvegarde de l'état d'origine.";
        ApplyButton.IsEnabled = changes.Count > 0 && Elevation.IsAdmin;
        if (!Elevation.IsAdmin) ApplyButton.Content = "Droits admin requis";
    }

    private void OnApply(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnClose(object sender, RoutedEventArgs e) => DialogResult = false;
}
