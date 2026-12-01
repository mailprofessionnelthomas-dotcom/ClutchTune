using System.Diagnostics;
using System.Globalization;
using System.Text;
using TuneOptimization.Core;

namespace TuneOptimization.Measure;

/// <summary>
/// Intégration optionnelle de PresentMon (outil open source d'Intel). TuneOptimization ne le télécharge JAMAIS :
/// tu récupères le .exe sur la page officielle et tu indiques son emplacement.
/// </summary>
public static class PresentMonRunner
{
    public const string OfficialPage = "https://github.com/GameTechDev/PresentMon/releases";

    private static readonly string[] FrameTimeColumns = { "MsBetweenPresents", "msBetweenPresents", "FrameTime", "MsBetweenAppStart", "MsBetweenSimulationStart" };

    public static async Task<FpsCapture> CaptureAsync(string presentMonExe, string processName, int seconds, string label,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (!File.Exists(presentMonExe)) throw new FileNotFoundException("PresentMon introuvable", presentMonExe);
        if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(processName)).Length == 0)
            throw new InvalidOperationException($"« {processName} » n'est pas lancé : démarre ta partie avant la capture.");

        var csv = Path.Combine(AppPaths.Measures, $"presentmon-{DateTime.Now:yyyyMMdd-HHmmss}.csv");
        var args = $"--process_name {processName} --output_file \"{csv}\" --timed {seconds} --terminate_after_timed " +
                   "--stop_existing_session --no_console_stats --v1_metrics";
        progress?.Report($"Capture en cours pendant {seconds} s : joue normalement…");
        Log.Info($"PresentMon : {presentMonExe} {args}");

        var result = await Task.Run(() => Proc.Run(presentMonExe, args, (seconds + 60) * 1000, new UTF8Encoding(false)), ct);
        if (!File.Exists(csv))
        {
            // Versions de PresentMon sans --v1_metrics : on relance sans
            args = args.Replace(" --v1_metrics", "");
            result = await Task.Run(() => Proc.Run(presentMonExe, args, (seconds + 60) * 1000, new UTF8Encoding(false)), ct);
        }

        if (!File.Exists(csv)) throw new InvalidOperationException($"PresentMon n'a rien enregistré : {result.All.Trim()}");
        var capture = ParseCsv(File.ReadAllLines(csv), processName, label);
        Log.Info($"FPS {label} : moyenne {capture.AvgFps:0}, 1 % low {capture.Low1Fps:0}, 0,1 % low {capture.Low01Fps:0}");
        return capture;
    }

    /// <summary>Analyse un CSV PresentMon (v1 ou v2).</summary>
    public static FpsCapture ParseCsv(IReadOnlyList<string> lines, string processName, string label)
    {
        if (lines.Count < 2) throw new InvalidOperationException("Fichier PresentMon vide.");
        var header = SplitCsv(lines[0]);
        var col = FrameTimeColumns.Select(c => header.FindIndex(h => h.Equals(c, StringComparison.OrdinalIgnoreCase))).FirstOrDefault(i => i >= 0, -1);
        if (col < 0) throw new InvalidOperationException("Colonne de temps de frame introuvable dans le CSV PresentMon.");

        var frames = new List<double>();
        foreach (var line in lines.Skip(1))
        {
            var cells = SplitCsv(line);
            if (cells.Count <= col) continue;
            if (double.TryParse(cells[col], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) && ms > 0 && ms < 1000)
                frames.Add(ms);
        }

        if (frames.Count < 10) throw new InvalidOperationException("Pas assez d'images capturées (le jeu était-il au premier plan ?).");
        return Compute(frames, processName, label);
    }

    /// <summary>1 % low = FPS moyen des 1 % d'images les plus lentes (plus sensible aux saccades qu'un simple centile).</summary>
    public static FpsCapture Compute(List<double> frametimesMs, string processName, string label)
    {
        var slowest = frametimesMs.OrderByDescending(x => x).ToList();
        double WorstAverage(double fraction) => slowest.Take(Math.Max(1, (int)Math.Round(fraction * slowest.Count))).Average();
        var mean = frametimesMs.Average();
        var std = Math.Sqrt(frametimesMs.Sum(x => (x - mean) * (x - mean)) / frametimesMs.Count);
        return new FpsCapture
        {
            Label = label,
            Time = DateTime.Now,
            Process = processName,
            Frames = frametimesMs.Count,
            DurationSec = frametimesMs.Sum() / 1000.0,
            AvgFps = 1000.0 / mean,
            Low1Fps = 1000.0 / WorstAverage(0.01),
            Low01Fps = 1000.0 / WorstAverage(0.001),
            FrametimeStdMs = std,
        };
    }

    private static List<string> SplitCsv(string line)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        foreach (var ch in line)
        {
            if (ch == '"') quoted = !quoted;
            else if (ch == ',' && !quoted)
            {
                cells.Add(sb.ToString().Trim());
                sb.Clear();
            }
            else sb.Append(ch);
        }

        cells.Add(sb.ToString().Trim());
        return cells;
    }
}

/// <summary>Comparaison avant/après avec un verdict honnête (bruit de mesure pris en compte).</summary>
public static class Comparison
{
    public sealed record Row(string Metric, string Before, string After, string Delta, string Verdict);

    public static List<Row> Compare(Snapshot? before, Snapshot? after, FpsCapture? fpsBefore, FpsCapture? fpsAfter)
    {
        var rows = new List<Row>();
        if (before != null && after != null)
        {
            rows.Add(Lower("RAM utilisée au repos", before.RamUsedMb, after.RamUsedMb, "Mo", 150));
            rows.Add(Lower("Processus actifs", before.Processes, after.Processes, "", 5));
            rows.Add(Lower("Services en cours", before.RunningServices, after.RunningServices, "", 3));
            rows.Add(Lower("Programmes au démarrage", before.StartupItems, after.StartupItems, "", 1));
            foreach (var pb in before.Pings.Where(p => p.Measurable))
            {
                var pa = after.Pings.FirstOrDefault(p => p.Target == pb.Target && p.Measurable);
                if (pa == null) continue;
                rows.Add(Lower($"Ping {pb.Target}", pb.AvgMs, pa.AvgMs, "ms", Math.Max(2, pb.JitterMs * 2)));
                rows.Add(Lower($"Jitter {pb.Target}", pb.JitterMs, pa.JitterMs, "ms", 1.5));
                rows.Add(Lower($"Perte {pb.Target}", pb.LossPct, pa.LossPct, "%", 1.5));
            }
        }

        if (fpsBefore != null && fpsAfter != null)
        {
            rows.Add(Higher("FPS moyens", fpsBefore.AvgFps, fpsAfter.AvgFps, 0.03));
            rows.Add(Higher("1 % low", fpsBefore.Low1Fps, fpsAfter.Low1Fps, 0.05));
            rows.Add(Higher("0,1 % low", fpsBefore.Low01Fps, fpsAfter.Low01Fps, 0.08));
            rows.Add(Lower("Irrégularité des frametimes", fpsBefore.FrametimeStdMs, fpsAfter.FrametimeStdMs, "ms", Math.Max(0.2, fpsBefore.FrametimeStdMs * 0.1)));
        }

        return rows;
    }

    private static string F(double v) => v.ToString(Math.Abs(v) >= 100 ? "0" : "0.#", CultureInfo.GetCultureInfo("fr-FR"));

    private static Row Lower(string metric, double before, double after, string unit, double noise)
    {
        var delta = after - before;
        var verdict = Math.Abs(delta) <= noise ? "Aucun effet mesurable" : delta < 0 ? "Mieux ✔" : "Moins bien ✖";
        var u = unit.Length > 0 ? " " + unit : "";
        return new Row(metric, F(before) + u, F(after) + u, (delta > 0 ? "+" : "") + F(delta) + u, verdict);
    }

    private static Row Higher(string metric, double before, double after, double relativeNoise)
    {
        var delta = after - before;
        var rel = before > 0 ? delta / before : 0;
        var verdict = Math.Abs(rel) <= relativeNoise ? "Aucun effet mesurable" : delta > 0 ? "Mieux ✔" : "Moins bien ✖";
        return new Row(metric, F(before), F(after), $"{(delta > 0 ? "+" : "")}{F(delta)} ({(rel > 0 ? "+" : "")}{rel * 100:0.#} %)", verdict);
    }
}
