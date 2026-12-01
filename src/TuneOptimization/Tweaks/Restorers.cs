namespace TuneOptimization.Tweaks;

/// <summary>Remet une action dans son état d'origine à partir de la sauvegarde JSON seule.</summary>
public static class Restorers
{
    public static void Restore(ActionRecord r, ApplyContext ctx)
    {
        switch (r.Kind)
        {
            case "reg": RegAction.Restore(r, ctx); break;
            case "svc": ServiceAction.Restore(r, ctx); break;
            case "task": TaskAction.Restore(r, ctx); break;
            case "plan": PowerPlanAction.Restore(r, ctx); break;
            case "overlay": OverlayAction.Restore(r, ctx); break;
            case "hiber": HibernateAction.Restore(r, ctx); break;
            case "mouse": MouseAccelAction.Restore(r, ctx); break;
            case "bcd": BcdAction.Restore(r, ctx); break;
            case "pagefile": PagefileAction.Restore(r, ctx); break;
            case "trim": TrimAction.Restore(r, ctx); break;
            case "tcp": TcpGlobalAction.Restore(r, ctx); break;
            case "nic": NicPropAction.Restore(r, ctx); break;
            case "dns": DnsAction.Restore(r, ctx); break;
            case "qos": QosAction.Restore(r, ctx); break;
            case "wlan": WlanAutoConfigAction.Restore(r, ctx); break;
            case "appx": AppxAction.Restore(r, ctx); break;
            case "winget": WingetUninstallAction.Restore(r, ctx); break;
            case "fn":
            case "appxprov":
                break; // non réversibles par nature (nettoyage)
            default:
                throw new InvalidOperationException($"Type d'action inconnu dans la sauvegarde : {r.Kind}");
        }
    }

    /// <summary>Vrai si la machine est revenue exactement à l'état sauvegardé (utilisé par l'autotest).</summary>
    public static bool AtOriginal(ActionRecord r) => r.Kind switch
    {
        "reg" or "overlay" or "nic" => RegAction.AtOriginal(r),
        "svc" => ServiceAction.AtOriginal(r),
        "task" => TaskAction.AtOriginal(r),
        "plan" => PowerPlanAction.AtOriginal(r),
        "hiber" => HibernateAction.AtOriginal(r),
        "mouse" => MouseAccelAction.AtOriginal(r),
        "bcd" => BcdAction.AtOriginal(r),
        "pagefile" => PagefileAction.AtOriginal(r),
        "trim" => TrimAction.AtOriginal(r),
        "tcp" => TcpGlobalAction.AtOriginal(r),
        "dns" => DnsAction.AtOriginal(r),
        "qos" => QosAction.AtOriginal(r),
        "wlan" => WlanAutoConfigAction.AtOriginal(r),
        "appx" => AppxAction.AtOriginal(r),
        "winget" => WingetUninstallAction.AtOriginal(r),
        _ => true,
    };
}
