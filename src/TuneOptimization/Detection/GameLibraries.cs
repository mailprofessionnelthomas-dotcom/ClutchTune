using System.Text.Json;
using System.Text.RegularExpressions;
using TuneOptimization.Core;

namespace TuneOptimization.Detection;

/// <summary>Jeux installés (Steam, Epic, Riot, Roblox) : emplacement et exécutable quand il est connu.</summary>
public static class GameLibraries
{
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly (string Name, string SteamDir, string[] RelExe)[] KnownSteam =
    {
        ("Counter-Strike 2", "Counter-Strike Global Offensive", new[] { @"game\bin\win64\cs2.exe" }),
        ("Dota 2", "dota 2 beta", new[] { @"game\bin\win64\dota2.exe" }),
        ("Deadlock", "Deadlock", new[] { @"game\bin\win64\deadlock.exe", @"game\bin\win64\project8.exe" }),
        ("Apex Legends", "Apex Legends", new[] { "r5apex_dx12.exe", "r5apex.exe" }),
        ("Rocket League", "rocketleague", new[] { @"Binaries\Win64\RocketLeague.exe" }),
        ("Rainbow Six Siege", "Tom Clancy's Rainbow Six Siege", new[] { "RainbowSix.exe", "RainbowSix_Vulkan.exe" }),
        ("PUBG", "PUBG", new[] { @"TslGame\Binaries\Win64\TslGame.exe" }),
        ("Marvel Rivals", "MarvelRivals", new[] { @"MarvelGame\Marvel\Binaries\Win64\Marvel-Win64-Shipping.exe" }),
        ("Overwatch 2", "Overwatch", new[] { "Overwatch.exe" }),
        ("THE FINALS", "THE FINALS", new[] { "Discovery.exe" }),
    };

    public static List<GameEntry> Find()
    {
        var games = new List<GameEntry>();
        try { FindSteam(games); } catch (Exception ex) { Log.Warn($"Bibliothèques Steam : {ex.Message}"); }
        try { FindEpic(games); } catch (Exception ex) { Log.Warn($"Manifestes Epic : {ex.Message}"); }
        try { FindRiotAndRoblox(games); } catch (Exception ex) { Log.Warn($"Riot/Roblox : {ex.Message}"); }
        Log.Info($"Jeux trouvés : {games.Count} ({string.Join(", ", games.Take(12).Select(g => g.Name))}{(games.Count > 12 ? "…" : "")})");
        return games;
    }

    public static IEnumerable<string> SteamLibraries()
    {
        var steam = Reg.Str("HKCU", @"Software\Valve\Steam", "SteamPath")
                    ?? Reg.Str("HKLM", @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath");
        if (string.IsNullOrWhiteSpace(steam)) return Array.Empty<string>();
        steam = steam.Replace('/', '\\');
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { steam };
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
        {
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\"", I))
                set.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        }

        return set.Where(Directory.Exists).ToList();
    }

    private static void FindSteam(List<GameEntry> games)
    {
        foreach (var lib in SteamLibraries())
        {
            var apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var acf in Directory.EnumerateFiles(apps, "appmanifest_*.acf"))
            {
                var txt = File.ReadAllText(acf);
                var name = Vdf(txt, "name");
                var dir = Vdf(txt, "installdir");
                if (name == null || dir == null) continue;
                if (Regex.IsMatch(name, @"Redistributable|Proton|Steam Linux Runtime|SteamVR|Wallpaper Engine|Soundtrack|Dedicated Server|\bSDK\b", I))
                    continue;
                var full = Path.Combine(apps, "common", dir);
                if (!Directory.Exists(full)) continue;
                var g = new GameEntry { Name = name, Launcher = "Steam", InstallDir = full };
                foreach (var known in KnownSteam.Where(k => k.SteamDir.Equals(dir, StringComparison.OrdinalIgnoreCase)))
                    g.Exe = known.RelExe.Select(r => Path.Combine(full, r)).FirstOrDefault(File.Exists);
                games.Add(g);
            }
        }
    }

    private static void FindEpic(List<GameEntry> games)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
        if (!Directory.Exists(dir)) return;
        foreach (var item in Directory.EnumerateFiles(dir, "*.item"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(item));
            var root = doc.RootElement;
            var cats = root.TryGetProperty("AppCategories", out var c) && c.ValueKind == JsonValueKind.Array
                ? c.EnumerateArray().Select(x => x.GetString() ?? "").ToList()
                : new List<string>();
            if (!cats.Contains("games")) continue;
            var name = root.TryGetProperty("DisplayName", out var n) ? n.GetString() ?? "" : "";
            if (Regex.IsMatch(name, @"^Hone\b|Unreal Engine|Launcher|Wallpaper", I)) continue;
            var loc = root.TryGetProperty("InstallLocation", out var l) ? l.GetString() ?? "" : "";
            var exe = root.TryGetProperty("LaunchExecutable", out var e) ? e.GetString() ?? "" : "";
            if (loc.Length == 0) continue;
            var g = new GameEntry { Name = name, Launcher = "Epic", InstallDir = loc };
            if (name.Equals("Fortnite", StringComparison.OrdinalIgnoreCase))
                exe = @"FortniteGame\Binaries\Win64\FortniteClient-Win64-Shipping.exe";
            if (exe.Length > 0)
            {
                var full = Path.Combine(loc, exe.Replace('/', '\\'));
                if (File.Exists(full)) g.Exe = full;
            }

            games.Add(g);
        }
    }

    private static void FindRiotAndRoblox(List<GameEntry> games)
    {
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady))
        {
            var riot = Path.Combine(drive.RootDirectory.FullName, "Riot Games");
            if (!Directory.Exists(riot)) continue;
            var val = Path.Combine(riot, @"VALORANT\live\ShooterGame\Binaries\Win64\VALORANT-Win64-Shipping.exe");
            if (File.Exists(val))
                games.Add(new GameEntry { Name = "VALORANT", Launcher = "Riot", InstallDir = Path.Combine(riot, "VALORANT"), Exe = val });
            var lol = Path.Combine(riot, @"League of Legends\Game\League of Legends.exe");
            if (File.Exists(lol))
                games.Add(new GameEntry { Name = "League of Legends", Launcher = "Riot", InstallDir = Path.Combine(riot, "League of Legends"), Exe = lol });
        }

        var versions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Roblox\Versions");
        if (Directory.Exists(versions))
        {
            var exe = Directory.EnumerateDirectories(versions)
                .Select(d => Path.Combine(d, "RobloxPlayerBeta.exe"))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
            if (exe != null)
                games.Add(new GameEntry { Name = "Roblox", Launcher = "Roblox", InstallDir = versions, Exe = exe });
        }
    }

    private static string? Vdf(string txt, string key)
    {
        var m = Regex.Match(txt, $"\"{Regex.Escape(key)}\"\\s+\"([^\"]*)\"", I);
        return m.Success ? m.Groups[1].Value : null;
    }
}
