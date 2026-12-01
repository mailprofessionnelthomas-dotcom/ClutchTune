using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using TuneOptimization.Core;
using TuneOptimization.ViewModels;

namespace TuneOptimization;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    /// <summary>Mode --screenshot : enregistre une image de chaque page puis ferme l'appli (lecture seule).</summary>
    public string? ScreenshotDir { get; init; }

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        Loaded += async (_, _) =>
        {
            try
            {
                await _vm.AnalyzeAsync();
                if (ScreenshotDir != null) await CaptureAllAsync(ScreenshotDir);
            }
            catch (Exception ex)
            {
                Log.Error("Analyse initiale", ex);
                if (ScreenshotDir != null) Application.Current.Shutdown(1);
                else MessageBox.Show($"L'analyse du PC a échoué : {ex.Message}", "TuneOptimization", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
    }

    private async Task CaptureAllAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        foreach (var key in new[] { "home", "tweaks", "network", "measures", "undo" })
        {
            _vm.CurrentKey = key;
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(700);
            var root = (FrameworkElement)Content;
            var dpi = VisualTreeHelper.GetDpi(root);
            var bmp = new RenderTargetBitmap((int)(root.ActualWidth * dpi.DpiScaleX), (int)(root.ActualHeight * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bmp.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            await using var fs = File.Create(Path.Combine(dir, $"{key}.png"));
            encoder.Save(fs);
        }

        Application.Current.Shutdown(0);
    }
}
