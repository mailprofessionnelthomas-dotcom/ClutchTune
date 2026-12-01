using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace TuneOptimization.Core;

public sealed record ProcResult(int ExitCode, string Out, string Err)
{
    public bool Ok => ExitCode == 0;
    public string All => (Out + Environment.NewLine + Err).Trim();
}

/// <summary>Lance les outils Windows (powercfg, sc, netsh, bcdedit, PowerShell…) sans fenêtre.</summary>
public static class Proc
{
    private static Encoding? _oem;

    private static Encoding Oem
    {
        get
        {
            if (_oem != null) return _oem;
            try
            {
                _oem = Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage);
            }
            catch
            {
                _oem = Encoding.UTF8;
            }

            return _oem;
        }
    }

    public static string Sys(string exe) => Path.Combine(Environment.SystemDirectory, exe);

    public static ProcResult Run(string file, string args, int timeoutMs = 120_000, Encoding? encoding = null)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding ?? Oem,
            StandardErrorEncoding = encoding ?? Oem,
        };

        using var p = new Process { StartInfo = psi };
        var so = new StringBuilder();
        var se = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (so) so.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (se) se.AppendLine(e.Data); };

        try
        {
            p.Start();
        }
        catch (Exception ex)
        {
            return new ProcResult(-1, "", ex.Message);
        }

        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        if (!p.WaitForExit(timeoutMs))
        {
            try { p.Kill(true); } catch { /* déjà terminé */ }
            return new ProcResult(-2, so.ToString(), "Délai dépassé");
        }

        p.WaitForExit();
        string o, e2;
        lock (so) o = so.ToString();
        lock (se) e2 = se.ToString();
        return new ProcResult(p.ExitCode, o, e2);
    }

    /// <summary>Windows PowerShell 5.1 (toujours présent sur Windows 10/11), sortie en UTF-8.</summary>
    public static ProcResult PowerShell(string script, int timeoutMs = 180_000)
    {
        var full = "$ProgressPreference='SilentlyContinue';$ErrorActionPreference='Continue';" +
                   "[Console]::OutputEncoding=[System.Text.Encoding]::UTF8;" + script;
        var b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        var exe = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        return Run(exe, $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {b64}", timeoutMs,
            new UTF8Encoding(false));
    }

    /// <summary>Met une chaîne entre apostrophes pour PowerShell.</summary>
    public static string Ps(string s) => "'" + s.Replace("'", "''") + "'";

    /// <summary>Ouvre une URL ou un fichier avec l'application par défaut.</summary>
    public static void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Log.Error($"Impossible d'ouvrir {target}", ex);
        }
    }
}
