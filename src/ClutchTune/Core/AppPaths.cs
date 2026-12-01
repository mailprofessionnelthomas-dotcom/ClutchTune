namespace ClutchTune.Core;

public static class AppInfo
{
    public const string Name = "ClutchTune";
    public static string Version => typeof(AppInfo).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
}

/// <summary>Dossiers de travail : sauvegardes, journaux, mesures.</summary>
public static class AppPaths
{
    public static string Root { get; private set; } = "";
    public static string Backups => Path.Combine(Root, "Sauvegardes");
    public static string Logs => Path.Combine(Root, "Journaux");
    public static string Measures => Path.Combine(Root, "Mesures");

    public static void Init(string? overrideRoot = null)
    {
        var candidates = overrideRoot != null
            ? new[] { overrideRoot }
            : new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), AppInfo.Name),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppInfo.Name),
            };

        foreach (var dir in candidates)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var probe = Path.Combine(dir, ".ecriture");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                Root = dir;
                break;
            }
            catch
            {
                // dossier non inscriptible (ex. ProgramData sans droits admin) : on essaie le suivant
            }
        }

        if (Root.Length == 0)
            Root = Path.Combine(Path.GetTempPath(), AppInfo.Name);

        Directory.CreateDirectory(Backups);
        Directory.CreateDirectory(Logs);
        Directory.CreateDirectory(Measures);
    }
}
