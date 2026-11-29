using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Windows;

namespace RAWGame;

/// <summary>Comet (service de communication GOG libre, d'imLinguin / Heroic) : succès, statistiques et temps de jeu GOG sans GOG Galaxy.
/// Sanctuary le lance (caché) juste avant un jeu GOG, avec le compte déjà connecté pour gogdl ; il s'arrête tout seul quand le jeu se ferme.</summary>
public partial class MainWindow
{
    const string GogClientId = "46899977096215655";
    static string CometPathFile => Path.Combine(Paths.Data, "comet_path.txt");
    static string GogUserFile => Path.Combine(Paths.Data, "gog_user.json");

    /// <summary>comet.exe : dossier « outils » de Sanctuary d'abord, puis le choix manuel, C:\Outils et Téléchargements.</summary>
    internal static string FindComet()
    {
        try
        {
            var bundled = Path.Combine(AppContext.BaseDirectory, "outils", "comet.exe");
            if (File.Exists(bundled)) return bundled;
            if (File.Exists(CometPathFile)) { var p = File.ReadAllText(CometPathFile).Trim(); if (File.Exists(p)) return p; }
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var d in new[] { @"C:\Outils", @"C:\Outils\comet", Path.Combine(home, "Downloads"), Path.Combine(home, "Téléchargements") })
                if (Directory.Exists(d)) { var f = Directory.GetFiles(d, "comet*.exe").OrderBy(x => x.Length).FirstOrDefault(); if (f != null) return f; }
        }
        catch { }
        return null;
    }

    void InitGogComet()
    {
        LaunchOption.CometHook = () => GogCometStartAsync();
        try { var f = FindComet(); CometLabel.Text = f ?? "comet.exe : à placer dans le dossier « outils » (ou à choisir)"; } catch { }
    }

    void CometChoose_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Choisir comet.exe", Filter = "comet|comet*.exe|Programmes|*.exe" };
        if (dlg.ShowDialog(this) != true) return;
        try { File.WriteAllText(CometPathFile, dlg.FileName); } catch { }
        CometLabel.Text = dlg.FileName; SetStatus("Comet : " + dlg.FileName);
    }

    static bool CometPortOpen()
    {
        try { using var c = new TcpClient(); return c.ConnectAsync("127.0.0.1", 9977).Wait(400) && c.Connected; } catch { return false; }
    }

    /// <summary>Lance Comet pour les succès GOG (sans effet si comet.exe, gogdl ou la connexion GOG manquent, ou si un service est déjà à l'écoute).</summary>
    internal async Task GogCometStartAsync()
    {
        try
        {
            var exe = FindComet();
            if (exe == null) return;
            if (Process.GetProcessesByName("comet").Length > 0 || CometPortOpen()) return;          // déjà lancé (ou GOG Galaxy est ouvert)
            if (FindGogdl() == null || !File.Exists(GogAuthFile)) { LogAdd("Comet : pas lancé (gogdl ou connexion GOG manquant)."); return; }
            await RunGogdl("auth", 60000);          // rafraîchit le jeton
            string at = null, rt = null, uid = null;
            if (JsonNode.Parse(File.ReadAllText(GogAuthFile)) is JsonObject o)
            {
                var c = o[GogClientId] as JsonObject ?? o.Select(kv => kv.Value as JsonObject).FirstOrDefault(x => x?["access_token"] != null);
                at = c?["access_token"]?.ToString(); rt = c?["refresh_token"]?.ToString(); uid = c?["user_id"]?.ToString();
            }
            if (string.IsNullOrEmpty(at) || string.IsNullOrEmpty(rt) || string.IsNullOrEmpty(uid)) { LogAdd("Comet : jeton GOG incomplet (refais « Connexion GOG »)."); return; }
            string user = null;
            try { user = JsonNode.Parse(File.ReadAllText(GogUserFile))?["username"]?.ToString(); } catch { }
            if (string.IsNullOrEmpty(user))
            {
                try
                {
                    var req = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Get, "https://embed.gog.com/userData.json");
                    req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", at);
                    using var r = await gogHttp.SendAsync(req);
                    var js = JsonNode.Parse(await r.Content.ReadAsStringAsync());
                    user = js?["username"]?.ToString();
                    if (!string.IsNullOrEmpty(user)) File.WriteAllText(GogUserFile, "{\"username\":\"" + user.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}");
                }
                catch { }
            }
            if (string.IsNullOrEmpty(user)) user = Environment.UserName;
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true, WorkingDirectory = Path.GetDirectoryName(exe) };
            foreach (var a in new[] { "--access-token", at, "--refresh-token", rt, "--user-id", uid, "--username", user, "--quit" }) psi.ArgumentList.Add(a);
            var p = Process.Start(psi);
            ChildJob.Add(p);
            int n = 0;
            void Pump(StreamReader r) => Task.Run(() => { try { string l; while ((l = r.ReadLine()) != null) if (n++ < 40) LogAdd("Comet : " + l); } catch { } });
            Pump(p.StandardError); Pump(p.StandardOutput);
            for (int i = 0; i < 25 && !p.HasExited && !CometPortOpen(); i++) await Task.Delay(200);          // attend qu'il écoute (port 9977) avant de lancer le jeu
            LogAdd(p.HasExited ? "Comet : s'est arrêté (code " + p.ExitCode + ")." : "Comet : prêt pour les succès GOG (compte " + user + ").");
        }
        catch (Exception ex) { LogAdd("Comet : " + ex.Message); }
    }
}
