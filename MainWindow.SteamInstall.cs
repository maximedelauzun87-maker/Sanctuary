using System.Windows;

namespace RAWGame;

public partial class MainWindow
{
    /// <summary>Numéro Steam d'un jeu : connu, sinon via IGDB, sinon recherche dans le magasin Steam par le nom.</summary>
    internal async Task<int> ResolveSteamAppAsync(Game g)
    {
        if (g.SteamApp > 0) return g.SteamApp;
        try { if (g.Id > 0) { var a = await igdb.SteamAppIdAsync(g.Id); if (a is > 0) { g.SteamApp = a.Value; return a.Value; } } } catch { }
        var n = NormName(g.Name);
        var terms = new List<string> { g.Name };
        var cut = System.Text.RegularExpressions.Regex.Split(g.Name ?? "", @"\s*(?::| - | – )\s*")[0].Trim();          // titre principal, sans sous-titre ni édition
        if (cut.Length >= 3 && cut != g.Name) terms.Add(cut);
        foreach (var term in terms)
        {
            try
            {
                var js = System.Text.Json.Nodes.JsonNode.Parse(await igdb.Http.GetStringAsync("https://store.steampowered.com/api/storesearch/?cc=fr&l=french&term=" + Uri.EscapeDataString(term)));
                var items = js?["items"] as System.Text.Json.Nodes.JsonArray ?? new();
                foreach (var it in items)
                    if (NormName(it?["name"]?.ToString()) == n && int.TryParse(it?["id"]?.ToString(), out var id) && id > 0) { g.SteamApp = id; return id; }
                foreach (var it in items)          // à défaut : un nom qui commence pareil (™, édition, sous-titre différents)
                {
                    var nn = NormName(it?["name"]?.ToString());
                    if (nn.Length >= 4 && n.Length >= 4 && (nn.StartsWith(n) || n.StartsWith(nn)) && int.TryParse(it?["id"]?.ToString(), out var id2) && id2 > 0) { g.SteamApp = id2; return id2; }
                }
            }
            catch { }
        }
        return 0;
    }

    /// <summary>Demande confirmation puis lance l'installation dans Steam : Steam affiche alors sa propre fenêtre (choix du disque / de la bibliothèque, espace nécessaire).</summary>
    internal async void InstallInSteam(Game g, Window owner = null)
    {
        var app = await ResolveSteamAppAsync(g);
        if (app > 0) { SteamUnfreeze(); await EnsureSteamSilentAsync(); if (bigWin != null && bigWin.IsVisible) { SteamDialogPad.Log = LogAdd; SteamDialogPad.Start(); } OpenUrl("steam://install/" + app); SteamWatchUntil = DateTime.Now.AddHours(6); SetStatus($"Steam : fenêtre d'installation de « {g.Name} »…"); }          // la manette pilote la boîte « Installer » de Steam
        else { OpenUrl("https://store.steampowered.com/search/?term=" + Uri.EscapeDataString(g.Name ?? "")); LogAdd($"Steam : numéro de « {g.Name} » introuvable automatiquement (IGDB et recherche du magasin)."); SetStatus($"Steam : « {g.Name} » introuvable automatiquement : la recherche du magasin Steam est ouverte."); }
    }

    /// <summary>Démarre Steam en arrière-plan (-silent : réduit dans la zone de notification, sans fenêtre) s'il n'est pas déjà lancé.</summary>
    internal static async Task EnsureSteamSilentAsync()
    {
        try
        {
            if (System.Diagnostics.Process.GetProcessesByName("steam").Length > 0) return;
            var exe = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamExe", null) as string;
            if (string.IsNullOrEmpty(exe) || !System.IO.File.Exists(exe)) return;
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-silent") { UseShellExecute = true });
            for (int i = 0; i < 40 && System.Diagnostics.Process.GetProcessesByName("steamwebhelper").Length == 0; i++) await Task.Delay(500);
            await Task.Delay(3000);      // laisse Steam finir de démarrer avant l'URL d'installation
        }
        catch { }
    }

    /// <summary>Lance un jeu Steam sans laisser la fenêtre de Steam à l'écran : s'il n'est pas ouvert, il démarre en -silent avec le jeu ; sinon l'URL est envoyée et sa fenêtre est réduite.</summary>
    internal static void LaunchSteamQuiet(int app, bool vr = false)
    {
        if (vr) { OpenUrl("steam://launch/" + app + "/VR"); SteamDialogPad.KeepBackground(25); return; }          // force le mode VR (SteamVR démarre ; Steam démarre aussi s'il est fermé)
        try
        {
            bool running = System.Diagnostics.Process.GetProcessesByName("steam").Length > 0;
            var exe = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamExe", null) as string;
            if (!running && !string.IsNullOrEmpty(exe) && System.IO.File.Exists(exe))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "-silent -applaunch " + app) { UseShellExecute = true });
            else OpenUrl("steam://rungameid/" + app);
        }
        catch { OpenUrl("steam://rungameid/" + app); }
        SteamDialogPad.KeepBackground(25);
    }
}
