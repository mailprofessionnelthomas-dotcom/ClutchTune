using System.Globalization;
using System.Management;
using System.Security.Principal;

namespace TuneOptimization.Core;

/// <summary>Requêtes WMI tolérantes : en cas d'erreur, liste vide + ligne dans le journal.</summary>
public static class Wmi
{
    public static List<ManagementObject> Query(string ns, string wql, int timeoutSec = 20)
    {
        var list = new List<ManagementObject>();
        try
        {
            var scope = new ManagementScope(ns);
            var options = new System.Management.EnumerationOptions
            {
                Timeout = TimeSpan.FromSeconds(timeoutSec),
                ReturnImmediately = true,
                Rewindable = false,
            };
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery(wql), options);
            foreach (ManagementObject o in searcher.Get())
                list.Add(o);
        }
        catch (Exception ex)
        {
            Log.Warn($"WMI {ns} « {wql} » : {ex.Message}");
        }

        return list;
    }

    public static string Str(ManagementBaseObject o, string prop)
    {
        try
        {
            return o[prop]?.ToString()?.Trim() ?? "";
        }
        catch
        {
            return "";
        }
    }

    public static long Long(ManagementBaseObject o, string prop, long fallback = 0)
    {
        try
        {
            var v = o[prop];
            return v == null ? fallback : Convert.ToInt64(v, CultureInfo.InvariantCulture);
        }
        catch
        {
            return fallback;
        }
    }

    public static ulong ULong(ManagementBaseObject o, string prop)
    {
        try
        {
            var v = o[prop];
            return v == null ? 0 : Convert.ToUInt64(v, CultureInfo.InvariantCulture);
        }
        catch
        {
            return 0;
        }
    }

    public static bool? Bool(ManagementBaseObject o, string prop)
    {
        try
        {
            var v = o[prop];
            return v == null ? null : Convert.ToBoolean(v, CultureInfo.InvariantCulture);
        }
        catch
        {
            return null;
        }
    }

    public static int[] IntArray(ManagementBaseObject o, string prop)
    {
        try
        {
            return o[prop] switch
            {
                Array a => a.Cast<object>().Select(x => Convert.ToInt32(x, CultureInfo.InvariantCulture)).ToArray(),
                null => Array.Empty<int>(),
                var x => new[] { Convert.ToInt32(x, CultureInfo.InvariantCulture) },
            };
        }
        catch
        {
            return Array.Empty<int>();
        }
    }

    /// <summary>Date WMI (format DMTF « 20200527000000.000000+000 ») vers DateTime.</summary>
    public static DateTime? Date(ManagementBaseObject o, string prop)
    {
        var s = Str(o, prop);
        if (s.Length < 8) return null;
        try
        {
            return ManagementDateTimeConverter.ToDateTime(s);
        }
        catch
        {
            return DateTime.TryParseExact(s[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d
                : null;
        }
    }
}

public static class Elevation
{
    public static bool IsAdmin
    {
        get
        {
            try
            {
                using var id = WindowsIdentity.GetCurrent();
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch
            {
                return false;
            }
        }
    }
}
