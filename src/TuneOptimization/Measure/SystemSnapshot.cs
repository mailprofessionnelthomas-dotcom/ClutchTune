using System.Diagnostics;
using System.ServiceProcess;
using System.Text.Encodings.Web;
using System.Text.Json;
using TuneOptimization.Core;
using TuneOptimization.Detection;

namespace TuneOptimization.Measure;

public sealed class PingStats
{
    public string Target { get; set; } = "";
    public string Address { get; set; } = "";
    public string Method { get; set; } = "ICMP";
    public int Sent { get; set; }
    public int Received { get; set; }
    public double AvgMs { get; set; }
    public double MinMs { get; set; }
    public double MaxMs { get; set; }
    public double JitterMs { get; set; }
    public double LossPct => Sent == 0 ? 100 : 100.0 * (Sent - Received) / Sent;
    public bool Measurable => Received > 0;
    public string Summary => Measurable
        ? $"{AvgMs:0.0} ms (jitter {JitterMs:0.0} ms, perte {LossPct:0.#} %)"
        : "non mesurable (ne répond pas au ping)";
}

public sealed class FpsCapture
{
    public string Label { get; set; } = "";
    public DateTime Time { get; set; }
    public string Process { get; set; } = "";
    public int Frames { get; set; }
    public double DurationSec { get; set; }
    public double AvgFps { get; set; }
    public double Low1Fps { get; set; }
    public double Low01Fps { get; set; }
    public double FrametimeStdMs { get; set; }
}

public sealed class Snapshot
{
    public string Label { get; set; } = "";
    public DateTime Time { get; set; }
    public double RamUsedMb { get; set; }
    public double RamTotalMb { get; set; }
    public int Processes { get; set; }
    public int RunningServices { get; set; }
    public int StartupItems { get; set; }
    public List<PingStats> Pings { get; set; } = new();
}

public sealed class MeasureData
{
    public List<Snapshot> Snapshots { get; set; } = new();
    public List<FpsCapture> Fps { get; set; } = new();
}

/// <summary>Mesures enregistrées dans Mesures\mesures.json (gardées entre deux lancements).</summary>
public static class MeasureStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static string FilePath => Path.Combine(AppPaths.Measures, "mesures.json");

    public static MeasureData Load()
    {
        try
        {
            return File.Exists(FilePath) ? JsonSerializer.Deserialize<MeasureData>(File.ReadAllText(FilePath), Options) ?? new MeasureData() : new MeasureData();
        }
        catch (Exception ex)
        {
            Log.Warn($"Mesures illisibles : {ex.Message}");
            return new MeasureData();
        }
    }

    public static void Save(MeasureData data)
    {
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(data, Options));
        }
        catch (Exception ex)
        {
            Log.Error("Enregistrement des mesures", ex);
        }
    }
}

public static class SystemMeter
{
    /// <summary>RAM / processus / services au repos : moyenne sur plusieurs secondes après une courte pause.</summary>
    public static async Task<Snapshot> MeasureAsync(string label, int settleSeconds, int sampleSeconds, CancellationToken ct = default)
    {
        await Task.Delay(TimeSpan.FromSeconds(settleSeconds), ct);
        var rams = new List<double>();
        var procs = new List<int>();
        double total = 0;
        for (int i = 0; i < Math.Max(1, sampleSeconds); i++)
        {
            var (t, avail) = Native.Memory();
            total = t / 1048576.0;
            rams.Add((t - avail) / 1048576.0);
            procs.Add(Process.GetProcesses().Length);
            await Task.Delay(1000, ct);
        }

        int services = 0;
        try
        {
            foreach (var s in ServiceController.GetServices())
            {
                if (s.Status == ServiceControllerStatus.Running) services++;
                s.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Comptage des services : {ex.Message}");
        }

        return new Snapshot
        {
            Label = label,
            Time = DateTime.Now,
            RamUsedMb = rams.Average(),
            RamTotalMb = total,
            Processes = (int)Math.Round(procs.Average()),
            RunningServices = services,
            StartupItems = StartupScanner.Scan().Count(e => e.Enabled),
        };
    }
}
