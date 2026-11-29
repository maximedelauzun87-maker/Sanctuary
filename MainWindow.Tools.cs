using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace RAWGame;

/// <summary>Page « Sauvegardes » (page hôte) et contenu de la catégorie « Mises à jour » des Paramètres.</summary>
public partial class MainWindow
{
    // ------------------------------------------------------------ petits outils d'interface
    TextBlock TlText(string t, double size = 13, bool bold = false, bool muted = false) =>
        new() { Text = t, FontSize = size, FontWeight = bold ? FontWeights.Bold : FontWeights.Normal, Foreground = muted ? Res("MutedBrush") : Res("TextBrush"), TextWrapping = TextWrapping.Wrap };

    Border TlCard(UIElement child) => new() { Background = Res("CardBrush"), CornerRadius = new CornerRadius(12), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 10), Child = child };

    Button TlBtn(string text, Action act, bool accent = false)
    {
        var b = new Button { Content = text, Padding = new Thickness(14, 7, 14, 7), Margin = new Thickness(0, 0, 8, 6) };
        if (accent) b.Style = (Style)FindResource("AccentButton");
        b.Click += (_, _) => act();
        return b;
    }

    // ------------------------------------------------------------ 4. Mises à jour Epic (Legendary)
    void BuildUpdatesPage()      // contenu de la catégorie « Mises à jour » des Paramètres
    {
        UpdPanel.Children.Clear();
        var status = TlText("", 12, false, true);
        var list = new StackPanel();
        var bar = new WrapPanel();
        bar.Children.Add(TlBtn("🔎  Vérifier les mises à jour Epic", () => _ = CheckEpicUpdatesAsync(list, status), true));
        UpdPanel.Children.Add(bar); UpdPanel.Children.Add(status); UpdPanel.Children.Add(list);
    }

    static List<string> CsvSplit(string line)
    {
        var res = new List<string>(); var sb = new System.Text.StringBuilder(); bool q = false;
        foreach (var c in line)
        {
            if (c == '"') q = !q;
            else if (c == ',' && !q) { res.Add(sb.ToString().Trim()); sb.Clear(); }
            else sb.Append(c);
        }
        res.Add(sb.ToString().Trim());
        return res;
    }

    async Task CheckEpicUpdatesAsync(StackPanel list, TextBlock status)
    {
        list.Children.Clear();
        if (FindLegendary() == null) { status.Text = "Legendary est introuvable (Paramètres > Epic)."; return; }
        status.Text = "Vérification en cours (cela peut prendre une minute)…";
        var (code, output) = await RunLegendary("list-installed --check-updates --csv", 240000);
        if (code != 0) { status.Text = "Échec de la vérification : " + (output ?? "").Trim(); return; }
        var lines = (output ?? "").Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Contains(',')).ToList();
        int h = lines.FindIndex(l => l.IndexOf("update", StringComparison.OrdinalIgnoreCase) >= 0 && l.IndexOf("app", StringComparison.OrdinalIgnoreCase) >= 0);
        if (h < 0) { status.Text = "Réponse de Legendary inattendue :\n" + string.Join("\n", lines.Take(8)); return; }
        var head = CsvSplit(lines[h]).Select(x => x.ToLowerInvariant()).ToList();
        int cApp = head.FindIndex(x => x.Contains("app name") || x == "app" || x == "app_name"), cTitle = head.FindIndex(x => x.Contains("title")),
            cUp = head.FindIndex(x => x.Contains("update")), cFrom = head.FindIndex(x => x.Contains("installed")), cTo = head.FindIndex(x => x.Contains("available"));
        int total = 0, todo = 0;
        foreach (var l in lines.Skip(h + 1))
        {
            var f = CsvSplit(l); if (f.Count <= Math.Max(cApp, cUp) || cApp < 0 || cUp < 0) continue;
            total++;
            if (!f[cUp].Equals("true", StringComparison.OrdinalIgnoreCase)) continue;
            todo++;
            var app = f[cApp]; var title = cTitle >= 0 && cTitle < f.Count ? f[cTitle] : app;
            var row = new DockPanel();
            var b = TlBtn("⬆  Mettre à jour", () =>
            {
                Game g2; lock (lib.Lock) g2 = lib.Games.Values.FirstOrDefault(x => LooseName(x.Name) == LooseName(title));
                g2 ??= new Game { Name = title };
                ShowNileInstall(g2, FindLegendary(), $"update {app} -y", "Legendary");
            }, true);
            b.Margin = new Thickness(10, 0, 0, 0); DockPanel.SetDock(b, Dock.Right); row.Children.Add(b);
            var sp = new StackPanel(); sp.Children.Add(TlText(title, 16, true));
            sp.Children.Add(TlText($"{(cFrom >= 0 && cFrom < f.Count ? f[cFrom] : "?")}  →  {(cTo >= 0 && cTo < f.Count ? f[cTo] : "?")}", 12, false, true));
            row.Children.Add(sp);
            list.Children.Add(TlCard(row));
        }
        status.Text = todo == 0 ? $"✔ Tout est à jour ({total} jeu(x) Epic installé(s))." : $"{todo} mise(s) à jour disponible(s) sur {total} jeu(x) Epic installé(s).";
    }
}
