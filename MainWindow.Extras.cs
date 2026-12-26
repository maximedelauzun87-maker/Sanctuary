using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Badge de la fiche jeu : patch disponible (RetroAchievements, jeux rétro), DLC et extensions (IGDB).</summary>
public partial class MainWindow
{
    readonly Dictionary<int, (string Text, string Tip, string Links)> extrasMem = new();

    /// <summary>Texte du badge et sa bulle d'aide ; (null, null) si rien à signaler.</summary>
    class ExtraRec { public string Text { get; set; } public string Tip { get; set; } public string Links { get; set; } public long At { get; set; } }
    static readonly SemaphoreSlim extrasGate = new(2);
    Dictionary<string, ExtraRec> extrasDisk;
    static string ExtrasFile => Path.Combine(Paths.Data, "badges_jeux.json");

    /// <summary>Lecture du cache sur disque (7 jours) ; sinon recherche en arrière-plan, deux à la fois, sans jamais toucher à l'interface.</summary>
    internal async Task<(string Text, string Tip, string Links)> ExtrasBadgeAsync(Game g)
    {
        lock (extrasMem) if (extrasMem.TryGetValue(g.Id, out var m)) return m;
        string key = NormName(g.Name);
        lock (extrasMem)
        {
            try { extrasDisk ??= Json.Read<Dictionary<string, ExtraRec>>(ExtrasFile) ?? new(); } catch { extrasDisk = new(); }
            if (extrasDisk.TryGetValue(key, out var rec) && DateTimeOffset.UtcNow.ToUnixTimeSeconds() - rec.At < (rec.Text == null ? 86400 : 7 * 86400) && (rec.Text == null || rec.Links != null)) { var r0 = (rec.Text, rec.Tip, rec.Links); extrasMem[g.Id] = r0; return r0; }
        }
        await extrasGate.WaitAsync();
        try
        {
            var res = await Task.Run(() => ExtrasComputeAsync(g));
            Dictionary<string, ExtraRec> snap;
            lock (extrasMem) { extrasDisk[key] = new ExtraRec { Text = res.Text, Tip = res.Tip, Links = res.Links, At = DateTimeOffset.UtcNow.ToUnixTimeSeconds() }; snap = new Dictionary<string, ExtraRec>(extrasDisk); }
            _ = Task.Run(() => { try { Json.Write(ExtrasFile, snap); } catch { } });
            return res;
        }
        finally { extrasGate.Release(); }
    }

    async Task<(string Text, string Tip, string Links)> ExtrasComputeAsync(Game g)
    {
        var parts = new List<string>(); var tips = new List<string>(); var links = new List<string>();
        try
        {
            string ra = RaPlatformOf(g);
            if (ra != null && !string.IsNullOrWhiteSpace(cfg.RaUser) && !string.IsNullOrWhiteSpace(cfg.RaKey))
            {
                var (raId, _) = await Sources.RaGameHashesAsync(new AchGame { Source = "ra", Name = g.Name, Detail = ra });
                var pl = Sources.RaPatches.ToList();
                if (raId > 0 && pl.Count > 0)
                {
                    bool fr = pl.Any(p => System.Text.RegularExpressions.Regex.IsMatch(p, @"\((Fr|French)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                    parts.Add("🩹 " + (fr ? "Patch FR / " : "Patch ") + "disponible" + (pl.Count > 1 ? " (" + pl.Count + ")" : ""));
                    links.Add("🩹  Patchs sur RetroAchievements\thttps://retroachievements.org/game/" + raId + "/hashes");
                    tips.Add("Versions qui demandent un patch (RetroAchievements) :\n" + string.Join("\n", pl.Take(6).Select(p => "• " + p)));
                }
            }
        }
        catch { }
        try
        {
            if (Igdb.HasIgdb)
            {
                var e = await Igdb.ExtrasAsync(g.Id);
                if (e != null)
                {
                    if (e.Value.Dlc > 0) { parts.Add("🧩 " + e.Value.Dlc + " DLC"); }
                    if (e.Value.Exp > 0) { parts.Add("➕ " + e.Value.Exp + (e.Value.Exp > 1 ? " extensions" : " extension")); }
                    if (e.Value.Other > 0) { parts.Add("🔁 remaster / remake"); }
                    if (!string.IsNullOrEmpty(e.Value.Url)) links.Add("IGDB : fiche du jeu\t" + e.Value.Url);
                    if (e.Value.Dlc > 0) links.Add("Chercher les DLC sur Steam\thttps://store.steampowered.com/search/?category1=21&term=" + Uri.EscapeDataString(g.Name));
                    if (e.Value.Names.Count > 0) tips.Add("Contenus liés (IGDB) :\n" + string.Join("\n", e.Value.Names.Take(8).Select(n => "• " + n)));
                }
            }
        }
        catch { }
        var res = parts.Count == 0 ? ((string)null, (string)null, (string)null) : (string.Join("  ·  ", parts), string.Join("\n\n", tips), string.Join("\n", links));
        lock (extrasMem) extrasMem[g.Id] = res;
        return res;
    }

    /// <summary>Une pastille de couleur par élément du résumé : patch (orange), DLC (violet), extension (bleu), remaster / remake (vert).</summary>
    internal static WrapPanel ExtrasPills(string text, double size)
    {
        var wp = new WrapPanel();
        foreach (var part in (text ?? "").Split(new[] { "  ·  " }, StringSplitOptions.RemoveEmptyEntries))
        {
            Color c = part.StartsWith("🩹") ? Color.FromRgb(0xF5, 0xA6, 0x23) : part.StartsWith("🧩") ? Color.FromRgb(0xB3, 0x88, 0xFF) : part.StartsWith("➕") ? Color.FromRgb(0x4F, 0xC3, 0xF7) : Color.FromRgb(0x7B, 0xD8, 0x8F);
            wp.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(size), Padding = new Thickness(size * 0.8, size * 0.3, size * 0.8, size * 0.3), Margin = new Thickness(0, 0, 8, 6),
                Background = new SolidColorBrush(Color.FromArgb(0x38, c.R, c.G, c.B)), BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, c.R, c.G, c.B)), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = part, FontSize = size, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(c) }
            });
        }
        return wp;
    }

    /// <summary>Pastille du badge (null si rien à afficher).</summary>
    internal static Border ExtrasPill(string text, string tip, double size, Brush fg)
    {
        var tb = new TextBlock { Text = text, FontSize = size, Foreground = fg, TextWrapping = TextWrapping.Wrap };
        var b = new Border { Child = tb, CornerRadius = new CornerRadius(size), Padding = new Thickness(size * 0.8, size * 0.35, size * 0.8, size * 0.35), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Color.FromArgb(0x55, 0x8B, 0x5C, 0xF6)) };
        if (!string.IsNullOrEmpty(tip)) b.ToolTip = tip;
        return b;
    }
}
