using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using TuneOptimization.Core;
using TuneOptimization.Diagnostics;

namespace TuneOptimization.Measure;

public sealed record PingTarget(string Name, string Address, int TcpPort = 0);

public static class PingTester
{
    /// <summary>Ping ICMP ; si la cible ne répond jamais et qu'un port TCP est connu, mesure le temps de connexion TCP à la place.</summary>
    public static async Task<PingStats> RunAsync(PingTarget target, int count = 100, int intervalMs = 50, CancellationToken ct = default)
    {
        var stats = new PingStats { Target = target.Name, Address = target.Address, Sent = count };
        var rtts = new List<double>();
        using (var ping = new Ping())
        {
            for (int i = 0; i < count && !ct.IsCancellationRequested; i++)
            {
                try
                {
                    var reply = await ping.SendPingAsync(target.Address, 1000);
                    if (reply.Status == IPStatus.Success) rtts.Add(reply.RoundtripTime == 0 ? 0.5 : reply.RoundtripTime);
                }
                catch
                {
                    // perte
                }

                await Task.Delay(intervalMs, ct);
                if (i == 9 && rtts.Count == 0 && target.TcpPort > 0) break; // ICMP filtré : on passe au TCP
            }
        }

        if (rtts.Count == 0 && target.TcpPort > 0)
        {
            stats.Method = $"TCP {target.TcpPort}";
            stats.Sent = Math.Min(count, 30);
            for (int i = 0; i < stats.Sent && !ct.IsCancellationRequested; i++)
            {
                var ms = await TcpConnectMs(target.Address, target.TcpPort, ct);
                if (ms != null) rtts.Add(ms.Value);
                await Task.Delay(intervalMs, ct);
            }
        }

        Fill(stats, rtts);
        return stats;
    }

    public static void Fill(PingStats stats, List<double> rtts)
    {
        stats.Received = rtts.Count;
        if (rtts.Count == 0) return;
        stats.AvgMs = rtts.Average();
        stats.MinMs = rtts.Min();
        stats.MaxMs = rtts.Max();
        stats.JitterMs = rtts.Count < 2 ? 0 : rtts.Zip(rtts.Skip(1), (a, b) => Math.Abs(b - a)).Average();
    }

    public static async Task<double?> TcpConnectMs(string address, int port, CancellationToken ct)
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(1500);
            var sw = Stopwatch.StartNew();
            await socket.ConnectAsync(IPAddress.Parse(address), port, cts.Token);
            return sw.Elapsed.TotalMilliseconds;
        }
        catch
        {
            return null;
        }
    }
}

/// <summary>Relais Steam Datagram Relay de Valve (serveurs CS2) en Europe, lus sur l'API publique de Steam.</summary>
public static class SdrRelays
{
    private static readonly HashSet<string> EuropeCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        "ams", "ams4", "fra", "fsn", "hel", "lhr", "lux", "lux1", "lux2", "mad", "par", "sto", "sto2", "vie", "waw", "bud", "lis", "mil", "prg",
    };

    public static async Task<List<PingTarget>> EuropeAsync(int max = 8, CancellationToken ct = default)
    {
        var list = new List<PingTarget>();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("TuneOptimization/" + AppInfo.Version);
            var json = await http.GetStringAsync("https://api.steampowered.com/ISteamApps/GetSDRConfig/v1/?appid=730", ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("pops", out var pops)) return list;
            foreach (var pop in pops.EnumerateObject())
            {
                var code = pop.Name;
                var v = pop.Value;
                var inEurope = EuropeCodes.Contains(code);
                if (!inEurope && v.TryGetProperty("geo", out var geo) && geo.ValueKind == JsonValueKind.Array && geo.GetArrayLength() >= 2)
                {
                    var lon = geo[0].GetDouble();
                    var lat = geo[1].GetDouble();
                    inEurope = lat is > 34 and < 72 && lon is > -25 and < 45;
                }

                if (!inEurope || !v.TryGetProperty("relays", out var relays) || relays.ValueKind != JsonValueKind.Array) continue;
                var ip = relays.EnumerateArray().Select(r => r.TryGetProperty("ipv4", out var a) ? a.GetString() : null).FirstOrDefault(a => a != null);
                if (ip == null) continue;
                var desc = v.TryGetProperty("desc", out var d) ? d.GetString() ?? code : code;
                list.Add(new PingTarget($"Valve {desc}", ip));
                if (list.Count >= max) break;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Liste des relais Valve indisponible : {ex.Message}");
        }

        return list;
    }

    public static List<PingTarget> Standard(string? gateway)
    {
        var list = new List<PingTarget>
        {
            new("Cloudflare (1.1.1.1)", "1.1.1.1", 443),
            new("Google (8.8.8.8)", "8.8.8.8", 443),
            new("Quad9 (9.9.9.9)", "9.9.9.9", 443),
        };
        if (!string.IsNullOrEmpty(gateway) && IPAddress.TryParse(gateway, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork)
            list.Insert(0, new PingTarget($"Ta box ({gateway})", gateway, 80));
        return list;
    }
}

public sealed class DnsResult
{
    public string Name { get; set; } = "";
    public string[] Servers { get; set; } = Array.Empty<string>();
    public double MedianMs { get; set; }
    public int Failures { get; set; }
    public int Queries { get; set; }
    public bool IsCurrent { get; set; }
    public string Display => Failures == Queries ? "ne répond pas" : $"{MedianMs:0.0} ms" + (Failures > 0 ? $" ({Failures} échec(s))" : "");
}

/// <summary>Mesure la vitesse de réponse de serveurs DNS (requêtes UDP brutes, sans passer par le cache Windows).</summary>
public static class DnsBench
{
    private static readonly string[] Domains =
    {
        "google.com", "youtube.com", "steampowered.com", "faceit.com", "discord.com", "twitch.tv", "cloudflare.com",
        "microsoft.com", "amazon.fr", "wikipedia.org", "reddit.com", "counter-strike.net",
    };

    public static async Task<List<DnsResult>> RunAsync(IEnumerable<(string Name, string[] Servers, bool Current)> candidates, CancellationToken ct = default)
    {
        var results = new List<DnsResult>();
        foreach (var (name, servers, current) in candidates)
        {
            var times = new List<double>();
            int failures = 0, queries = 0;
            for (int round = 0; round < 2; round++)
            {
                foreach (var domain in Domains)
                {
                    queries++;
                    var ms = await QueryMs(servers[0], domain, ct);
                    if (ms == null) failures++;
                    else times.Add(ms.Value);
                }
            }

            times.Sort();
            results.Add(new DnsResult
            {
                Name = name,
                Servers = servers,
                MedianMs = times.Count == 0 ? 9999 : times[times.Count / 2],
                Failures = failures,
                Queries = queries,
                IsCurrent = current,
            });
        }

        return results.OrderBy(r => r.Failures * 1000 + r.MedianMs).ToList();
    }

    public static async Task<double?> QueryMs(string server, string domain, CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient(AddressFamily.InterNetwork);
            udp.Connect(IPAddress.Parse(server), 53);
            var id = (ushort)Random.Shared.Next(1, 65535);
            var packet = BuildQuery(id, domain);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(1500);
            var sw = Stopwatch.StartNew();
            await udp.SendAsync(packet, cts.Token);
            while (true)
            {
                var res = await udp.ReceiveAsync(cts.Token);
                if (res.Buffer.Length >= 2 && (res.Buffer[0] << 8 | res.Buffer[1]) == id)
                    return sw.Elapsed.TotalMilliseconds;
            }
        }
        catch
        {
            return null;
        }
    }

    public static byte[] BuildQuery(ushort id, string domain)
    {
        var bytes = new List<byte> { (byte)(id >> 8), (byte)(id & 0xFF), 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
        foreach (var label in domain.Split('.'))
        {
            var b = Encoding.ASCII.GetBytes(label);
            bytes.Add((byte)b.Length);
            bytes.AddRange(b);
        }

        bytes.AddRange(new byte[] { 0x00, 0x00, 0x01, 0x00, 0x01 });
        return bytes.ToArray();
    }

    public static List<(string Name, string[] Servers, bool Current)> Candidates(IReadOnlyList<string> current, string? gateway)
    {
        var list = new List<(string, string[], bool)>();
        if (current.Count > 0) list.Add(($"Actuel ({string.Join(", ", current)})", current.ToArray(), true));
        if (!string.IsNullOrEmpty(gateway) && !current.Contains(gateway)) list.Add(($"Ta box / FAI ({gateway})", new[] { gateway }, false));
        list.Add(("Cloudflare", new[] { "1.1.1.1", "1.0.0.1" }, false));
        list.Add(("Google", new[] { "8.8.8.8", "8.8.4.4" }, false));
        list.Add(("Quad9", new[] { "9.9.9.9", "149.112.112.112" }, false));
        return list;
    }
}

/// <summary>Test de bufferbloat : ping au repos puis pendant un téléchargement saturant (fichier de données, jamais exécuté).</summary>
public static class BufferbloatTest
{
    public static async Task<BufferbloatSummary> RunAsync(IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var target = new PingTarget("Cloudflare", "1.1.1.1", 443);
        progress?.Report("Ping au repos…");
        var idle = await PingTester.RunAsync(target, 30, 100, ct);

        progress?.Report("Ping pendant un téléchargement…");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        long bytes = 0;
        var sw = Stopwatch.StartNew();
        var download = Task.Run(async () =>
        {
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("TuneOptimization/" + AppInfo.Version);
                // Le serveur de test refuse les fichiers de plus de 25 Mo : on enchaîne des blocs sur 4 connexions
                var tasks = Enumerable.Range(0, 4).Select(async _ =>
                {
                    var buffer = new byte[81920];
                    while (!cts.Token.IsCancellationRequested)
                    {
                        using var resp = await http.GetAsync("https://speed.cloudflare.com/__down?bytes=25000000", HttpCompletionOption.ResponseHeadersRead, cts.Token);
                        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"HTTP {(int)resp.StatusCode}");
                        await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token);
                        int n;
                        while ((n = await stream.ReadAsync(buffer, cts.Token)) > 0) Interlocked.Add(ref bytes, n);
                    }
                });
                await Task.WhenAll(tasks);
            }
            catch
            {
                // arrêt volontaire du téléchargement
            }
        }, cts.Token);

        await Task.Delay(2000, ct);
        var loaded = await PingTester.RunAsync(target, 40, 150, ct);
        var seconds = sw.Elapsed.TotalSeconds;
        cts.Cancel();
        try { await download; } catch { /* annulé */ }

        var summary = new BufferbloatSummary
        {
            IdleMs = idle.AvgMs,
            LoadedMs = loaded.AvgMs,
            DownloadMbps = bytes * 8 / 1e6 / Math.Max(1, seconds),
        };
        var delta = loaded.Measurable && idle.Measurable && summary.DownloadMbps >= 1 ? loaded.AvgMs - idle.AvgMs : double.NaN;
        summary.Grade = double.IsNaN(delta) ? "?" : delta switch { < 5 => "A+", < 30 => "A", < 60 => "B", < 200 => "C", < 400 => "D", _ => "F" };
        Log.Info($"Bufferbloat : {summary.Grade} ({summary.IdleMs:0} → {summary.LoadedMs:0} ms, {summary.DownloadMbps:0} Mbit/s)");
        return summary;
    }
}

/// <summary>Bouton « Réparer le réseau ».</summary>
public static class NetworkRepair
{
    public static List<string> Run()
    {
        var lines = new List<string>();
        void Step(string label, string exe, string args)
        {
            var r = Proc.Run(Proc.Sys(exe), args, 120_000);
            var line = $"{(r.Ok ? "OK" : "Échec")} : {label}";
            lines.Add(line);
            if (r.Ok) Log.Ok(label);
            else Log.Warn($"{label} : {r.All.Trim()}");
        }

        Step("Cache DNS vidé", "ipconfig.exe", "/flushdns");
        Step("Winsock réinitialisé", "netsh.exe", "winsock reset");
        Step("Pile IP réinitialisée", "netsh.exe", "int ip reset");
        Step("Adresse IP relâchée", "ipconfig.exe", "/release");
        Step("Nouvelle adresse IP demandée", "ipconfig.exe", "/renew");
        lines.Add("Redémarre le PC pour terminer la réparation (winsock et IP).");
        return lines;
    }
}
