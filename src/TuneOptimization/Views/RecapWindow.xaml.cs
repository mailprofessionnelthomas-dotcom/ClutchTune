using System.Windows;
using TuneOptimization.Core;
using TuneOptimization.Engine;

namespace TuneOptimization.Views;

public partial class RecapWindow : Window
{
    public RecapWindow(ApplyReport report)
    {
        InitializeComponent();
        Items.ItemsSource = report.Results
            .OrderBy(r => r.Status switch
            {
                ResultStatus.Failed => 0,
                ResultStatus.Partial => 1,
                ResultStatus.Applied => 2,
                ResultStatus.AlreadyOk => 3,
                _ => 4,
            })
            .ToList();
        CountsText.Text = $"{report.Count(ResultStatus.Applied)} appliquée(s) · {report.Count(ResultStatus.AlreadyOk)} déjà en place · " +
                          $"{report.Count(ResultStatus.Partial)} partielle(s) · {report.Count(ResultStatus.Failed)} échec(s) · " +
                          $"{report.Count(ResultStatus.NotApplicable)} ignorée(s) — en {(report.Ended - report.Started).TotalSeconds:0} s";
        RestoreText.Text = $"{report.RestorePointMessage} Sauvegarde : {report.SessionFile}";
        RebootText.Text = report.RebootNeeded ? "Redémarre le PC pour que tout soit pris en compte." : "";
    }

    private void OnOpenLog(object sender, RoutedEventArgs e) => Proc.Open(Log.FilePath);
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
