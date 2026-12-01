namespace TuneOptimization.Core;

public static class AppInfo
{
    public const string Name = "TuneOptimization";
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
        if (overrideRoot == null) MigrateLegacy();
    }

    /// <summary>
    /// L'appli s'appelait « ClutchTune » en v1.0.0 : on reprend ses sauvegardes et mesures pour que « Tout annuler »
    /// les retrouve. Copie seulement les fichiers absents ; l'ancien dossier n'est jamais supprimé.
    /// </summary>
    private static void MigrateLegacy()
    {
        foreach (var legacyRoot in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "ClutchTune"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClutchTune"),
                 })
        {
            foreach (var (sub, target) in new[] { ("Sauvegardes", Backups), ("Mesures", Measures) })
            {
                var source = Path.Combine(legacyRoot, sub);
                if (!Directory.Exists(source)) continue;
                foreach (var file in Directory.EnumerateFiles(source))
                {
                    try
                    {
                        var dest = Path.Combine(target, Path.GetFileName(file));
                        if (!File.Exists(dest)) File.Copy(file, dest);
                    }
                    catch
                    {
                        // fichier illisible : on garde l'ancien dossier intact, rien d'autre à faire
                    }
                }
            }
        }
    }
}
