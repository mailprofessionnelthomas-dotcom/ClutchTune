using TuneOptimization.Core;
using TuneOptimization.Tweaks;

namespace TuneOptimization.Engine;

public sealed record Progress(int Done, int Total, string Current);

public enum ResultStatus { Applied, AlreadyOk, NotApplicable, Partial, Failed }

public sealed class TweakResult
{
    public string Id { get; set; } = "";
    public string Title { get; set; } = "";
    public string Category { get; set; } = "";
    public ResultStatus Status { get; set; }
    public bool Reversible { get; set; } = true;
    public List<string> Details { get; } = new();

    public string StatusLabel => Status switch
    {
        ResultStatus.Applied => "Appliqué",
        ResultStatus.AlreadyOk => "Déjà en place",
        ResultStatus.NotApplicable => "Ignoré",
        ResultStatus.Partial => "Partiel",
        ResultStatus.Failed => "Échec",
        _ => "",
    };
}

public sealed class ApplyReport
{
    public List<TweakResult> Results { get; } = new();
    public bool RestorePointOk { get; set; }
    public string RestorePointMessage { get; set; } = "";
    public string SessionFile { get; set; } = "";
    public bool RebootNeeded { get; set; }
    public bool Aborted { get; set; }
    public DateTime Started { get; set; }
    public DateTime Ended { get; set; }
    public int Count(ResultStatus s) => Results.Count(r => r.Status == s);
}

public sealed class UndoReport
{
    public int Restored { get; set; }
    public int Failed { get; set; }
    public int NotReversible { get; set; }
    public bool RebootNeeded { get; set; }
    public List<string> Details { get; } = new();
}

public sealed class PreviewLine
{
    public string Text { get; set; } = "";
    public string Current { get; set; } = "";
    public bool AlreadyOk { get; set; }
    public bool Reversible { get; set; } = true;
}

public sealed class PreviewItem
{
    public required Tweak Tweak { get; init; }
    public required Applicability Applicability { get; init; }
    public List<PreviewLine> Lines { get; } = new();
    public bool NothingToDo => Lines.Count == 0 || Lines.All(l => l.AlreadyOk);
}

/// <summary>Applique, prévisualise et annule les optimisations. Règle d'or : jamais de modif sans sauvegarde écrite avant.</summary>
public static class TweakEngine
{
    public static List<PreviewItem> Preview(IEnumerable<Tweak> tweaks, TweakContext ctx, IProgress<Progress>? progress = null)
    {
        var list = tweaks.ToList();
        if (list.Any(t => t.Category == Category.Bloatware)) AppxCache.Refresh();
        var items = new List<PreviewItem>();
        for (int i = 0; i < list.Count; i++)
        {
            var t = list[i];
            progress?.Report(new Progress(i, list.Count, t.Title));
            var app = SafeWhen(t, ctx);
            var item = new PreviewItem { Tweak = t, Applicability = app };
            if (app.IsApplicable)
            {
                foreach (var a in SafeActions(t, ctx))
                {
                    item.Lines.Add(new PreviewLine
                    {
                        Text = a.Describe(),
                        Current = Safe(a.Current, "?"),
                        AlreadyOk = Safe(a.IsApplied, false),
                        Reversible = a.Reversible,
                    });
                }
            }

            items.Add(item);
        }

        return items;
    }

    /// <summary>Vrai si toutes les actions de l'optimisation sont déjà en place.</summary>
    public static bool IsFullyApplied(Tweak t, TweakContext ctx)
    {
        if (!SafeWhen(t, ctx).IsApplicable) return false;
        var actions = SafeActions(t, ctx);
        return actions.Count > 0 && actions.All(a => a.Reversible && Safe(a.IsApplied, false));
    }

    public static ApplyReport Apply(IReadOnlyList<Tweak> tweaks, TweakContext ctx, string profile,
        IProgress<Progress>? progress = null, Func<bool>? askEnableRestore = null,
        bool createRestorePoint = true, bool skipNetworkRestart = false,
        Func<string, bool>? continueWithoutRestorePoint = null)
    {
        var report = new ApplyReport { Started = DateTime.Now };
        var applyCtx = new ApplyContext { SkipNetworkRestart = skipNetworkRestart };
        Log.Info($"===== Application : profil {profile}, {tweaks.Count} optimisation(s) =====");

        if (createRestorePoint)
        {
            progress?.Report(new Progress(0, tweaks.Count, "Création du point de restauration…"));
            var (ok, message) = RestorePoint.Create($"TuneOptimization {DateTime.Now:dd/MM/yyyy HH:mm}", askEnableRestore);
            report.RestorePointOk = ok;
            report.RestorePointMessage = message;
            if (ok) Log.Ok(message);
            else Log.Warn(message);
            if (!ok && continueWithoutRestorePoint != null && !continueWithoutRestorePoint(message))
            {
                report.Aborted = true;
                report.Ended = DateTime.Now;
                Log.Info("Application annulée par l'utilisateur (pas de point de restauration).");
                return report;
            }
        }
        else
        {
            report.RestorePointMessage = "Point de restauration non demandé.";
        }

        var session = new BackupSession
        {
            Id = BackupStore.NewId(),
            CreatedAt = DateTime.Now,
            Machine = Environment.MachineName,
            Windows = ctx.Sys.Windows.FriendlyName,
            AppVersion = AppInfo.Version,
            Profile = profile,
            RestorePoint = report.RestorePointOk,
            RestorePointNote = report.RestorePointMessage,
        };
        BackupStore.Save(session);
        report.SessionFile = BackupStore.FileOf(session);

        if (tweaks.Any(t => t.Category == Category.Bloatware)) AppxCache.Refresh();

        for (int i = 0; i < tweaks.Count; i++)
        {
            var t = tweaks[i];
            progress?.Report(new Progress(i, tweaks.Count, t.Title));
            var res = new TweakResult
            {
                Id = t.Id,
                Title = t.Title,
                Category = Labels.Of(t.Category),
                Reversible = t.Reversible,
            };
            report.Results.Add(res);

            var app = SafeWhen(t, ctx);
            if (!app.IsApplicable)
            {
                res.Status = ResultStatus.NotApplicable;
                res.Details.Add(app.Reason ?? "Non applicable.");
                Log.Skip($"{t.Id} {t.Title} : {app.Reason}");
                continue;
            }

            IReadOnlyList<TweakAction> actions;
            try
            {
                actions = t.Actions(ctx);
            }
            catch (Exception ex)
            {
                res.Status = ResultStatus.Failed;
                res.Details.Add($"Préparation impossible : {ex.Message}");
                Log.Error($"{t.Id} préparation", ex);
                continue;
            }

            if (actions.Count == 0)
            {
                res.Status = ResultStatus.NotApplicable;
                res.Details.Add("Rien à modifier sur ce PC.");
                continue;
            }

            var entry = new BackupEntry { TweakId = t.Id, Title = t.Title, Category = t.Category.ToString(), AppliedAt = DateTime.Now };
            int applied = 0, failed = 0;
            foreach (var a in actions)
            {
                if (Safe(a.IsApplied, false))
                {
                    res.Details.Add($"Déjà en place : {a.Describe()}");
                    continue;
                }

                ActionRecord rec;
                try
                {
                    rec = a.Capture();
                    rec.Reversible = a.Reversible && rec.Reversible;
                }
                catch (Exception ex)
                {
                    failed++;
                    res.Details.Add($"Sauvegarde impossible, rien n'a été modifié : {a.Describe()} ({ex.Message})");
                    Log.Error($"Capture {a.Describe()}", ex);
                    continue;
                }

                entry.Records.Add(rec);
                if (!session.Entries.Contains(entry)) session.Entries.Add(entry);
                BackupStore.Save(session); // la sauvegarde est sur le disque AVANT la modification

                try
                {
                    a.Apply(applyCtx);
                    var verified = !a.Reversible || Safe(a.IsApplied, false);
                    rec.Status = verified ? "appliquée" : "appliquée (non vérifiée)";
                    applied++;
                    res.Details.Add($"{(verified ? "OK" : "À vérifier après redémarrage")} : {a.Describe()}");
                    Log.Ok(a.Describe());
                }
                catch (Exception ex)
                {
                    rec.Status = "échec";
                    rec.Error = ex.Message;
                    failed++;
                    res.Details.Add($"Échec : {a.Describe()} — {ex.Message}");
                    Log.Error(a.Describe(), ex);
                }

                BackupStore.Save(session);
            }

            res.Status = failed == 0
                ? (applied == 0 ? ResultStatus.AlreadyOk : ResultStatus.Applied)
                : (applied > 0 ? ResultStatus.Partial : ResultStatus.Failed);
            if (t.NeedsReboot && applied > 0) applyCtx.RebootNeeded = true;
        }

        progress?.Report(new Progress(tweaks.Count, tweaks.Count, "Finalisation…"));
        PostApply(applyCtx);
        report.RebootNeeded = applyCtx.RebootNeeded;
        report.Ended = DateTime.Now;
        BackupStore.Save(session);
        Log.Info($"===== Fin : {report.Count(ResultStatus.Applied)} appliquée(s), {report.Count(ResultStatus.AlreadyOk)} déjà en place, " +
                 $"{report.Count(ResultStatus.Partial)} partielle(s), {report.Count(ResultStatus.Failed)} échec(s) =====");
        return report;
    }

    /// <summary>Annule tout ce qui correspond au filtre, de la modif la plus récente à la plus ancienne.</summary>
    public static UndoReport Undo(Func<BackupEntry, bool> filter, IProgress<Progress>? progress = null, bool skipNetworkRestart = false)
    {
        var report = new UndoReport();
        var ctx = new ApplyContext { SkipNetworkRestart = skipNetworkRestart };
        var sessions = BackupStore.LoadAll().OrderByDescending(s => s.CreatedAt).ToList();
        var work = sessions
            .SelectMany(s => Enumerable.Reverse(s.Entries).Where(filter)
                .SelectMany(e => Enumerable.Reverse(e.Records).Where(r => !r.Restored).Select(r => (Session: s, Entry: e, Record: r))))
            .ToList();
        Log.Info($"===== Annulation : {work.Count} modification(s) à remettre =====");

        for (int i = 0; i < work.Count; i++)
        {
            var (s, e, r) = work[i];
            progress?.Report(new Progress(i, work.Count, r.Description));
            if (!r.Reversible)
            {
                r.Restored = true;
                r.RestoreError = "non réversible";
                report.NotReversible++;
                report.Details.Add($"Non réversible (nettoyage) : {r.Description}");
            }
            else
            {
                try
                {
                    Restorers.Restore(r, ctx);
                    r.Restored = true;
                    r.RestoreError = null;
                    report.Restored++;
                    Log.Ok($"Remis comme avant : {r.Description}");
                }
                catch (Exception ex)
                {
                    r.RestoreError = ex.Message;
                    report.Failed++;
                    report.Details.Add($"Échec : {r.Description} — {ex.Message}");
                    Log.Error($"Annulation {r.Description}", ex);
                }
            }

            BackupStore.Save(s);
        }

        progress?.Report(new Progress(work.Count, work.Count, "Finalisation…"));
        PostApply(ctx);
        report.RebootNeeded = ctx.RebootNeeded || work.Any(w => w.Record.Kind is "bcd" or "pagefile" or "svc" or "nic");
        Log.Info($"===== Annulation terminée : {report.Restored} remise(s), {report.Failed} échec(s), {report.NotReversible} non réversible(s) =====");
        return report;
    }

    public static Dictionary<Category, int> PendingByCategory()
    {
        var d = new Dictionary<Category, int>();
        foreach (var e in BackupStore.LoadAll().SelectMany(s => s.Entries))
        {
            var n = e.Records.Count(r => !r.Restored && r.Reversible);
            if (n == 0 || e.CategoryEnum is not { } c) continue;
            d[c] = d.TryGetValue(c, out var v) ? v + n : n;
        }

        return d;
    }

    private static void PostApply(ApplyContext ctx)
    {
        foreach (var adapter in ctx.AdaptersToRestart)
        {
            if (ctx.SkipNetworkRestart)
            {
                ctx.RebootNeeded = true;
                Log.Info($"Carte « {adapter} » : réglages pris en compte au prochain redémarrage.");
            }
            else
            {
                NicPropAction.RestartAdapter(adapter);
            }
        }

        Native.BroadcastSettingChange("Policy");
        Native.BroadcastSettingChange("ImmersiveColorSet");
    }

    private static Applicability SafeWhen(Tweak t, TweakContext ctx)
    {
        try
        {
            return t.When(ctx);
        }
        catch (Exception ex)
        {
            Log.Error($"{t.Id} applicabilité", ex);
            return Applicability.No($"Vérification impossible : {ex.Message}");
        }
    }

    private static IReadOnlyList<TweakAction> SafeActions(Tweak t, TweakContext ctx)
    {
        try
        {
            return t.Actions(ctx);
        }
        catch (Exception ex)
        {
            Log.Error($"{t.Id} actions", ex);
            return Array.Empty<TweakAction>();
        }
    }

    private static T Safe<T>(Func<T> f, T fallback)
    {
        try
        {
            return f();
        }
        catch
        {
            return fallback;
        }
    }
}
