using System.IO;
using System.Windows;

namespace RAWGame;

public partial class MainWindow
{
    bool metaAchBusy;
    static string MetaAchFile => Path.Combine(Paths.Data, "meta_achievements.txt");

    /// <summary>Adresse du profil meta-achievements.org : première ligne utile de meta_achievements.txt (pseudo ou adresse complète).</summary>
    static string MetaAchUrl()
    {
        try
        {
            if (!File.Exists(MetaAchFile))
                File.WriteAllText(MetaAchFile, "# Pseudo (ou adresse complète) de ton profil sur meta-achievements.org\r\nMetadel87\r\n", new System.Text.UTF8Encoding(true));
            var l = File.ReadAllLines(MetaAchFile).Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0 && !x.StartsWith("#"));
            if (string.IsNullOrWhiteSpace(l)) return null;
            return l.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? l : "https://meta-achievements.org/achievements?username=" + Uri.EscapeDataString(l);
        }
        catch { return null; }
    }

    void MetaSet_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            MetaAchUrl();          // crée le fichier avec le pseudo par défaut s'il n'existe pas
            var l = File.ReadAllLines(MetaAchFile).Select(x => x.Trim()).FirstOrDefault(x => x.Length > 0 && !x.StartsWith("#"));
            MetaAchBox.Text = l ?? "";
            MetaAchInfoRefresh();
        }
        catch { }
    }

    void MetaAchInfoRefresh()
    {
        var n = achStore.Meta?.Count ?? 0;
        MetaAchInfo.Text = n == 0 ? "Pas encore synchronisé." : $"{n} jeu(x), {achStore.Meta.Sum(g => g.Earned)}/{achStore.Meta.Sum(g => g.Total)} succès débloqués · dernière lecture : {DateTimeOffset.FromUnixTimeSeconds((long)achStore.MetaUpdated).LocalDateTime:dd/MM/yyyy HH:mm}";
    }

    void MetaAchBox_LostFocus(object sender, RoutedEventArgs e)
    {
        try { var v = MetaAchBox.Text.Trim(); if (v.Length > 0) File.WriteAllText(MetaAchFile, "# Pseudo (ou adresse complète) de ton profil sur meta-achievements.org\r\n" + v + "\r\n", new System.Text.UTF8Encoding(true)); } catch { }
    }

    async void MetaSync_Click(object sender, RoutedEventArgs e)
    {
        MetaAchBox_LostFocus(null, null);
        MetaAchInfo.Text = "Lecture du profil… (une fenêtre s'ouvre ; connecte-toi au site si besoin)";
        bool ok = await SyncMetaAchAsync(true);
        if (ok) MetaAchInfoRefresh(); else MetaAchInfo.Text = "Aucun jeu lu. Vérifie le pseudo et que ton casque est bien associé sur meta-achievements.org (voir le Journal).";
    }

    void MetaOpen_Click(object sender, RoutedEventArgs e) { var u = MetaAchUrl(); if (u != null) OpenUrl(u); }

    /// <summary>Jeux Meta Quest et succès (débloqués / total) lus sur le profil meta-achievements.org : ajoutés aux succès, à la bibliothèque et à la collection « Meta Quest 3 ».</summary>
    internal async Task<bool> SyncMetaAchAsync(bool visible)
    {
        if (metaAchBusy) return false;
        var url = MetaAchUrl(); if (url == null) return false;
        metaAchBusy = true;
        try
        {
            var w = new MetaAchWindow(this, url, !visible); w.Show();
            var games = await w.Result;
            if (games == null || games.Count == 0) return false;
            achStore.Meta = games; achStore.MetaUpdated = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            achStore.Combine(); achStore.Save();
            EnsureQuestList(games.Select(g => g.Name));
            BuildColList(); RefreshLibrary();
            if (page == "ach") ApplyAchView();
            LogAdd($"Meta Quest : {games.Count} jeu(x) lus sur meta-achievements.org, {games.Sum(g => g.Earned)}/{games.Sum(g => g.Total)} succès débloqués.");
            return true;
        }
        catch (Exception ex) { LogAdd("Meta Quest (succès) : " + ex.Message); return false; }
        finally { metaAchBusy = false; }
    }

    /// <summary>Au démarrage : lecture discrète (si les données ont plus de 12 h) ; si le site demande de se connecter, la fenêtre s'ouvre une fois.</summary>
    async Task MetaAchStartupAsync()
    {
        await Task.Delay(100000);
        double age = (DateTimeOffset.UtcNow.ToUnixTimeSeconds() - achStore.MetaUpdated) / 3600.0;
        if (achStore.Meta != null && achStore.Meta.Count > 0 && age < 12) return;
        if (MetaAchUrl() == null) return;
        if (await SyncMetaAchAsync(false)) return;
        await SyncMetaAchAsync(true);
    }
}
