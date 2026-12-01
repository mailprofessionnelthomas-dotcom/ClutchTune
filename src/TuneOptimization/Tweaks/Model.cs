using TuneOptimization.Detection;

namespace TuneOptimization.Tweaks;

public enum Category { Gaming, Services, Bloatware, Startup, Privacy, Network, Cleanup, WindowsUpdate, Security, Repair }

/// <summary>✅ gain prouvé, 🟡 marginal, ⚠️ risqué (les ❌ ne sont pas implémentés).</summary>
public enum Level { Proven, Marginal, Risky }

[Flags]
public enum ProfileSet
{
    None = 0,
    Sur = 1,
    Gaming = 2,
    Agressif = 4,
    GA = Gaming | Agressif,
    All = Sur | Gaming | Agressif,
}

public enum ApplyState { Applicable, NotApplicable, Locked }

public sealed record Applicability(ApplyState State, string? Reason = null)
{
    public static readonly Applicability Yes = new(ApplyState.Applicable);
    public static Applicability No(string reason) => new(ApplyState.NotApplicable, reason);
    public static Applicability Lock(string reason) => new(ApplyState.Locked, reason);
    public bool IsApplicable => State == ApplyState.Applicable;
}

/// <summary>Confirmations données dans l'interface.</summary>
public sealed class UserChoices
{
    /// <summary>« Je n'utilise ni le Game Pass ni l'appli Xbox »</summary>
    public bool NoXbox { get; set; }

    /// <summary>« Je n'utilise pas le Bluetooth »</summary>
    public bool NoBluetooth { get; set; }

    /// <summary>Nombre de semaines de pause de Windows Update (1 à 5).</summary>
    public int PauseWeeks { get; set; } = 2;

    /// <summary>Serveurs DNS choisis après le test (vide = rien).</summary>
    public List<string> DnsServers { get; set; } = new();
}

public sealed class TweakContext
{
    public required SystemInfo Sys { get; init; }
    public required UserChoices Choices { get; init; }
}

public sealed class Tweak
{
    public required string Id { get; init; }
    public required Category Category { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public string Gain { get; init; } = "";
    public Level Level { get; init; } = Level.Marginal;
    public ProfileSet Profiles { get; init; } = ProfileSet.None;
    public string? Warning { get; init; }
    public bool NeedsReboot { get; init; }
    public bool Reversible { get; init; } = true;
    public string? Source { get; init; }
    public Func<TweakContext, Applicability> When { get; init; } = _ => Applicability.Yes;

    /// <summary>Raison de ne PAS cocher l'optimisation par défaut sur ce PC (null = cochée selon le profil).</summary>
    public Func<TweakContext, string?>? NotByDefault { get; init; }
    public required Func<TweakContext, IReadOnlyList<TweakAction>> Actions { get; init; }

    public override string ToString() => $"{Id} {Title}";
}

public static class Labels
{
    public static string Of(Category c) => c switch
    {
        Category.Gaming => "Gaming",
        Category.Services => "Services",
        Category.Bloatware => "Applis préinstallées",
        Category.Startup => "Programmes au démarrage",
        Category.Privacy => "Télémétrie, pubs et IA",
        Category.Network => "Réseau",
        Category.Cleanup => "Nettoyage",
        Category.WindowsUpdate => "Windows Update",
        Category.Security => "Sécurité (avancé)",
        Category.Repair => "Réparer les anciens tweaks",
        _ => c.ToString(),
    };

    public static string Of(Level l) => l switch
    {
        Level.Proven => "✅ Gain prouvé",
        Level.Marginal => "🟡 Gain marginal",
        Level.Risky => "⚠️ Risqué",
        _ => "",
    };

    public static string Of(ProfileSet p)
    {
        if (p == ProfileSet.None) return "Perso uniquement";
        var parts = new List<string>();
        if (p.HasFlag(ProfileSet.Sur)) parts.Add("Sûr");
        if (p.HasFlag(ProfileSet.Gaming)) parts.Add("Gaming");
        if (p.HasFlag(ProfileSet.Agressif)) parts.Add("Agressif");
        return string.Join(" · ", parts);
    }
}
