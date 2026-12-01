namespace TuneOptimization.Tweaks;

/// <summary>
/// Une modification élémentaire. Cycle : Capture (état d'origine → sauvegarde JSON) puis Apply, et plus tard
/// Restore à partir de la sauvegarde seule (le programme peut avoir été fermé entre-temps).
/// </summary>
public abstract class TweakAction
{
    public abstract string Kind { get; }

    /// <summary>Ce que l'action va faire, en clair (aperçu et journal).</summary>
    public abstract string Describe();

    /// <summary>État actuel, en clair (aperçu).</summary>
    public virtual string Current() => "";

    /// <summary>Vrai si la machine est déjà dans l'état visé (rien à faire).</summary>
    public abstract bool IsApplied();

    public abstract ActionRecord Capture();

    public abstract void Apply(ApplyContext ctx);

    public virtual bool Reversible => true;
}

/// <summary>Une action telle qu'elle est enregistrée dans la sauvegarde JSON.</summary>
public sealed class ActionRecord
{
    public string Kind { get; set; } = "";
    public string Description { get; set; } = "";
    public Dictionary<string, string?> P { get; set; } = new();
    public Dictionary<string, string?> O { get; set; } = new();
    public bool Reversible { get; set; } = true;
    public string Status { get; set; } = "en attente";
    public string? Error { get; set; }
    public bool Restored { get; set; }
    public string? RestoreError { get; set; }

    public string? Get(string key) => P.TryGetValue(key, out var v) ? v : null;
    public string? Orig(string key) => O.TryGetValue(key, out var v) ? v : null;
}

/// <summary>Effets à regrouper pendant une application ou une annulation (redémarrage de cartes réseau, etc.).</summary>
public sealed class ApplyContext
{
    public HashSet<string> AdaptersToRestart { get; } = new(StringComparer.OrdinalIgnoreCase);
    public bool RebootNeeded { get; set; }
    public bool ExplorerRefresh { get; set; }
    public bool SkipNetworkRestart { get; set; }
}
