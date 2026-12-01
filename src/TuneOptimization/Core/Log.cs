using System.Text;

namespace TuneOptimization.Core;

/// <summary>Journal détaillé : fichier texte daté + derniers messages en mémoire pour l'interface.</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static readonly List<string> Recent = new();

    public static string FilePath { get; private set; } = "";
    public static event Action<string>? LineWritten;

    public static IReadOnlyList<string> RecentLines
    {
        get { lock (Gate) return Recent.ToList(); }
    }

    public static void Init()
    {
        FilePath = Path.Combine(AppPaths.Logs, $"tuneoptimization-{DateTime.Now:yyyy-MM-dd}.log");
        Info($"=== {AppInfo.Name} {AppInfo.Version} démarré ({Environment.OSVersion.VersionString}) ===");
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Ok(string message) => Write("OK", message);
    public static void Warn(string message) => Write("ATTENTION", message);
    public static void Skip(string message) => Write("IGNORÉ", message);

    public static void Error(string message, Exception? ex = null) =>
        Write("ERREUR", ex == null ? message : $"{message} — {ex.GetType().Name}: {ex.Message}");

    private static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} [{level}] {message}";
        lock (Gate)
        {
            try
            {
                if (FilePath.Length > 0)
                    File.AppendAllText(FilePath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch
            {
                // le journal ne doit jamais faire planter le programme
            }

            Recent.Add(line);
            if (Recent.Count > 3000)
                Recent.RemoveRange(0, 1000);
        }

        LineWritten?.Invoke(line);
    }
}
