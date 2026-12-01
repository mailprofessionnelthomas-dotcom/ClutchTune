using System.Text;
using System.Windows;
using TuneOptimization.Core;

namespace TuneOptimization;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var args = e.Args;

        // Modes sans interface : --detect <dossier> (lecture seule) et --selftest <dossier> [--ci] [--with-apps]
        var detect = Array.IndexOf(args, "--detect");
        var selftest = Array.IndexOf(args, "--selftest");
        if (detect >= 0 || selftest >= 0)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var flag = Math.Max(detect, selftest);
            var outDir = flag + 1 < args.Length && !args[flag + 1].StartsWith("--", StringComparison.Ordinal)
                ? args[flag + 1]
                : Path.Combine(AppContext.BaseDirectory, "autotest");
            Directory.CreateDirectory(outDir);
            AppPaths.Init(Path.Combine(outDir, "donnees"));
            Log.Init();
            var options = new SelfTestOptions
            {
                Ci = args.Contains("--ci"),
                WithApps = args.Contains("--with-apps"),
                Quick = args.Contains("--quick") || args.Contains("--ci"),
            };
            Task.Run(async () =>
            {
                int code;
                try
                {
                    code = selftest >= 0 ? await SelfTest.RunAsync(outDir, options) : await SelfTest.DetectOnlyAsync(outDir);
                }
                catch (Exception ex)
                {
                    Log.Error("Autotest interrompu", ex);
                    File.AppendAllText(Path.Combine(outDir, "rapport.txt"), $"{Environment.NewLine}ERREUR FATALE : {ex}{Environment.NewLine}");
                    code = 3;
                }

                Dispatcher.Invoke(() => Shutdown(code));
            });
            return;
        }

        var shot = Array.IndexOf(args, "--screenshot");
        AppPaths.Init();
        Log.Init();
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Error("Erreur inattendue", ex.Exception);
            MessageBox.Show($"Erreur inattendue : {ex.Exception.Message}\n\nDétails dans le journal :\n{Log.FilePath}",
                "TuneOptimization", MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };
        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            Log.Error("Tâche en erreur", ex.Exception);
            ex.SetObserved();
        };

        var window = new MainWindow
        {
            ScreenshotDir = shot >= 0 && shot + 1 < args.Length ? args[shot + 1] : null,
        };
        MainWindow = window;
        window.Show();
    }
}
