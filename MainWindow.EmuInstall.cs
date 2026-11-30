using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows;

namespace RAWGame;

/// <summary>Émulateurs intégrés : téléchargés et installés (mode portable) dans C:\Users\<nom>\Emulateurs.</summary>
public partial class MainWindow
{
    /// <summary>Dossier des émulateurs : C:\Users\<nom>\Emulateurs (un sous-dossier par console).</summary>
    static string EmuRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Emulateurs");
    static string EmuDir(string key) => Path.Combine(EmuRoot, key);
    readonly HashSet<string> emuInstalling = new();

    static HttpClient EmuHttp()
    {
        var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All, AllowAutoRedirect = true }) { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Sanctuary/4.0 (+Windows)");
        h.DefaultRequestHeaders.Accept.ParseAdd("*/*");
        return h;
    }

    /// <summary>Adresse du téléchargement de l'émulateur (GitHub, sinon page officielle) et format du fichier.</summary>
    async Task<string> EmuDownloadUrlAsync(HttpClient http, string key)
    {
        bool Zip(string n) => n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        bool SevenZ(string n) => n.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);
        switch (key)
        {
            case "ps1": return await GitHubAssetAsync(http, "stenzek/duckstation", n => Zip(n) && n.Contains("windows", StringComparison.OrdinalIgnoreCase) && n.Contains("x64", StringComparison.OrdinalIgnoreCase) && !n.Contains("arm", StringComparison.OrdinalIgnoreCase) && !n.Contains("symbols", StringComparison.OrdinalIgnoreCase) && !n.Contains("debug", StringComparison.OrdinalIgnoreCase));
            case "ps2": return await GitHubAssetAsync(http, "PCSX2/pcsx2", n => (SevenZ(n) || Zip(n)) && n.Contains("windows-x64", StringComparison.OrdinalIgnoreCase) && n.Contains("Qt", StringComparison.OrdinalIgnoreCase) && !n.Contains("symbols", StringComparison.OrdinalIgnoreCase));
            case "x360":
            {
                var u = await GitHubAssetAsync(http, "xenia-canary/xenia-canary-releases", n => Zip(n) && n.Contains("windows", StringComparison.OrdinalIgnoreCase) && !n.Contains("debug", StringComparison.OrdinalIgnoreCase));
                return u ?? "https://github.com/xenia-canary/xenia-canary-releases/releases/latest/download/xenia_canary_windows.zip";
            }
            case "snes": return await GitHubAssetAsync(http, "snes9xgit/snes9x", n => Zip(n) && n.Contains("win32-x64", StringComparison.OrdinalIgnoreCase));
            case "psp":
            {
                var u = await GitHubAssetAsync(http, "hrydgard/ppsspp", n => Zip(n) && n.Contains("win", StringComparison.OrdinalIgnoreCase));
                if (u != null) return u;
                var html = await http.GetStringAsync("https://www.ppsspp.org/download/");
                var m = Regex.Match(html, @"href=""([^""]*ppsspp_win\.zip)""", RegexOptions.IgnoreCase);
                if (!m.Success) m = Regex.Match(html, @"href=""([^""]*(?:win|windows)[^""]*\.zip)""", RegexOptions.IgnoreCase);
                if (!m.Success) return null;
                var href = m.Groups[1].Value; return href.StartsWith("http") ? href : new Uri(new Uri("https://www.ppsspp.org/"), href).ToString();
            }
            case "wii":
            {
                var html = await http.GetStringAsync("https://dolphin-emu.org/download/");
                var m = Regex.Match(html, @"href=""(https://dl\.dolphin-emu\.org/[^""]*x64[^""]*\.7z)""", RegexOptions.IgnoreCase);
                return m.Success ? m.Groups[1].Value : null;
            }
        }
        return null;
    }

    async Task<string> Ensure7zrAsync(HttpClient http)
    {
        var exe = Path.Combine(EmuRoot, "7zr.exe");
        if (File.Exists(exe)) return exe;
        Directory.CreateDirectory(Path.GetDirectoryName(exe));
        await File.WriteAllBytesAsync(exe, await http.GetByteArrayAsync("https://www.7-zip.org/a/7zr.exe"));
        return exe;
    }

    /// <summary>Télécharge et installe l'émulateur de la console. Renvoie null si tout va bien, sinon le message d'erreur.</summary>
    internal async Task<string> EmuInstallAsync(string key)
    {
        var def = Emulators.Of(key); if (def == null) return "Console inconnue.";
        lock (emuInstalling) if (!emuInstalling.Add(key)) return "Installation déjà en cours.";
        try
        {
            await Dispatcher.InvokeAsync(() => SetStatus($"⬇ Téléchargement de {def.Label}…"));
            using var http = EmuHttp();
            var url = await EmuDownloadUrlAsync(http, key);
            if (url == null) return $"Téléchargement de {def.Label} introuvable : installez-le à la main et indiquez son .exe au premier lancement.";
            var dir = EmuDir(key);
            var tmp = Path.Combine(Path.GetTempPath(), "sanctuary_emu_" + key + Path.GetExtension(new Uri(url).AbsolutePath));
            await File.WriteAllBytesAsync(tmp, await http.GetByteArrayAsync(url));
            await Dispatcher.InvokeAsync(() => SetStatus($"Installation de {def.Label}…"));
            if (Directory.Exists(dir)) { try { Directory.Delete(dir, true); } catch { } }
            Directory.CreateDirectory(dir);
            if (tmp.EndsWith(".7z", StringComparison.OrdinalIgnoreCase))
            {
                var z = await Ensure7zrAsync(http);
                var psi = new ProcessStartInfo(z) { UseShellExecute = false, CreateNoWindow = true };
                psi.ArgumentList.Add("x"); psi.ArgumentList.Add("-y"); psi.ArgumentList.Add("-o" + dir); psi.ArgumentList.Add(tmp);
                using var p = Process.Start(psi); await Task.Run(() => p.WaitForExit(300000));
            }
            else await Task.Run(() => ZipFile.ExtractToDirectory(tmp, dir, true));
            try { File.Delete(tmp); } catch { }
            // mode portable : les réglages restent dans le dossier de l'émulateur
            string exe = null;
            foreach (var name in def.Exes) { exe = Directory.EnumerateFiles(dir, name, SearchOption.AllDirectories).FirstOrDefault(); if (exe != null) break; }
            exe ??= Directory.EnumerateFiles(dir, "*.exe", SearchOption.AllDirectories).FirstOrDefault(f => Regex.IsMatch(Path.GetFileName(f), key switch { "ps1" => "duckstation", "ps2" => "pcsx2", "psp" => "ppsspp", "snes" => "snes9x", "x360" => "xenia", _ => "dolphin" }, RegexOptions.IgnoreCase));
            if (exe == null) return $"{def.Label} téléchargé, mais son programme est introuvable dans l'archive.";
            if (key is "ps1" or "ps2" or "wii" or "x360") { try { File.WriteAllText(Path.Combine(Path.GetDirectoryName(exe), "portable.txt"), ""); } catch { } }
            if (key == "psp") { try { Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(exe), "memstick")); } catch { } }
            cfg.EmuExes[key] = exe; cfg.Save();
            await Dispatcher.InvokeAsync(() => SetStatus($"✔ {def.Label} installé."));
            return null;
        }
        catch (Exception ex) { return $"{def.Label} : {ex.Message}"; }
        finally { lock (emuInstalling) emuInstalling.Remove(key); }
    }

    /// <summary>Installe en arrière-plan les émulateurs des consoles dont on a des ROM et qui n'en ont pas encore.</summary>
    internal async Task EmuInstallMissingAsync()
    {
        foreach (var key in emuCache.Entries.Select(e => e.Console).Distinct().ToList())
        {
            try
            {
                if (EmuExeFor(key) != null) continue;
                var err = await EmuInstallAsync(key);
                if (err != null) { LogAdd("Émulateur : " + err); await Dispatcher.InvokeAsync(() => SetStatus("✖ " + err)); }
            }
            catch (Exception ex) { LogAdd("Émulateur : " + ex.Message); }
        }
    }
}
