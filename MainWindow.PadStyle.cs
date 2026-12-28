using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Réglages par référence de manette (identifiant USB, ex. 045E:028E) : disposition des lettres et nom affichés en bas de Big Picture. « * » = toutes les manettes.</summary>
internal static class PadProfiles
{
    static string F => Path.Combine(Paths.Data, "manette_profils.txt");

    static Dictionary<string, (string Style, string Name)> Load()
    {
        var d = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (File.Exists(F))
                foreach (var l in File.ReadAllLines(F))
                {
                    var p = l.Split('|'); if (p.Length < 2 || p[0].Trim().Length == 0) continue;
                    d[p[0].Trim()] = (p[1].Trim().ToLowerInvariant(), p.Length > 2 ? p[2].Trim() : "");
                }
            else
            {
                // anciens fichiers (avant les profils par manette) : repris comme réglage « toutes les manettes »
                var sf = Path.Combine(Paths.Data, "manette_style.txt"); var nf = Path.Combine(Paths.Data, "manette_nom.txt");
                string st = File.Exists(sf) ? File.ReadAllText(sf).Trim().ToLowerInvariant() : "", nm = File.Exists(nf) ? File.ReadAllText(nf).Trim() : "";
                if (st is "xbox" or "sony" or "nintendo" || nm.Length > 0) d["*"] = (st is "xbox" or "sony" or "nintendo" ? st : "", nm);
            }
        }
        catch { }
        return d;
    }

    /// <summary>Réglage de cette manette, sinon celui de « toutes », sinon vide.</summary>
    public static (string Style, string Name) Get(string key)
    {
        var d = Load();
        if (!string.IsNullOrEmpty(key) && d.TryGetValue(key, out var v) && (v.Style.Length > 0 || v.Name.Length > 0)) return v;
        return d.TryGetValue("*", out var all) ? all : ("", "");
    }

    public static (string Style, string Name) GetExact(string key) => Load().TryGetValue(key ?? "*", out var v) ? v : ("", "");

    public static void Set(string key, string style, string name)
    {
        try
        {
            var d = Load(); key = string.IsNullOrEmpty(key) ? "*" : key;
            if ((style ?? "").Length == 0 && (name ?? "").Length == 0) d.Remove(key); else d[key] = (style ?? "", name ?? "");
            Directory.CreateDirectory(Paths.Data);
            File.WriteAllLines(F, d.Select(x => x.Key + "|" + x.Value.Style + "|" + x.Value.Name));
            foreach (var old in new[] { "manette_style.txt", "manette_nom.txt" }) { var o = Path.Combine(Paths.Data, old); if (File.Exists(o)) File.Delete(o); }          // migrés dans le fichier de profils
        }
        catch { }
    }
}

public partial class MainWindow
{
    Border padStyleCard; TextBox nameRef; ComboBox styleCombo; TextBlock padStyleInfo; string padStyleKey = "*"; bool padStyleLoading;

    internal string FirstPadKey(int rank = 0, int count = 0)
    {
        try
        {
            var all = PadsPresent();
            if (count > 0) { var xi = all.Where(x => x.Key.StartsWith("045E:")).ToList(); if (xi.Count == count) all = xi; }          // les emplacements XInput ne correspondent qu'aux manettes vues comme des Xbox : on cherche la manette utilisée parmi elles
            var p = count > 1 && all.Count == count && rank >= 0 && rank < all.Count ? all[rank] : all.FirstOrDefault();
            bool ds4 = false; try { ds4 = Ds4Running(); } catch { }
            if (ds4 && (p.Key == null || p.Key == "045E:028E")) return "054C:05C4";
            return p.Key;
        }
        catch { return null; }
    }

    /// <summary>Carte « Boutons affichés en bas de Big Picture » des Paramètres : la disposition des lettres est retenue pour CHAQUE référence de manette (détectée automatiquement), donc elle se réapplique toute seule à la reconnexion.</summary>
    void EnsurePadStyleCard()
    {
        try
        {
            return;          // plus de réglage manuel : les boutons et le nom suivent la manette utilisée
#pragma warning disable CS0162
            if (PadStyleHost == null) return;
            if (padStyleCard == null)
            {
                var box = new StackPanel();
                padStyleInfo = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Res("TextBrush"), Margin = new Thickness(0, 0, 0, 8), FontWeight = FontWeights.SemiBold };
                box.Children.Add(padStyleInfo);
                box.Children.Add(new TextBlock { Text = "Choisis la disposition des boutons de ta manette (c'est retenu pour cette référence et réappliqué dès qu'elle est reconnue), puis le nom affiché en bas de Big Picture.", Foreground = Res("MutedBrush"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
                styleCombo = new ComboBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left };
                var items = new[] { ("", "Automatique (d'après la référence)"), ("xbox", "Xbox (A B X Y)"), ("sony", "PlayStation (✕ ○ □ △)"), ("nintendo", "Nintendo / 8BitDo (B en bas, A à droite)"), ("sega", "Sega (A B C, 8BitDo M30)") };
                foreach (var (k, n) in items) styleCombo.Items.Add(new ComboBoxItem { Content = n, Tag = k });
                styleCombo.SelectionChanged += (_, _) =>
                {
                    if (padStyleLoading) return;
                    var k = (styleCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
                    var nm = nameRef?.Text.Trim() ?? "";
                    if (k is "nintendo" or "sega" && nm.Length == 0) { nm = FirstPadModel() is { Length: > 0 } dn && dn.StartsWith("8BitDo") ? dn : (k == "sega" ? "8BitDo M30" : "8BitDo SN30 Pro"); padStyleLoading = true; nameRef.Text = nm; padStyleLoading = false; }
                    PadProfiles.Set(padStyleKey, k, nm);
                    SetStatus("🎮 Boutons de Big Picture pour " + (padStyleKey == "*" ? "toutes les manettes" : padStyleKey) + " : " + (k.Length == 0 ? "automatique" : k) + " (visible à la prochaine ouverture de Big Picture)");
                };
                box.Children.Add(styleCombo);
                box.Children.Add(new TextBlock { Text = "Nom affiché (vide = nom détecté)", Foreground = Res("MutedBrush"), Margin = new Thickness(0, 10, 0, 4) });
                nameRef = new TextBox { Width = 300, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(6, 4, 6, 4) };
                nameRef.LostFocus += (_, _) => { if (padStyleLoading) return; var cur = PadProfiles.GetExact(padStyleKey); var typed = nameRef.Text.Trim(); if (typed == (FirstPadModel() ?? "")) typed = ""; PadProfiles.Set(padStyleKey, cur.Style, typed); };
                box.Children.Add(nameRef);
                padStyleCard = new Border { CornerRadius = new CornerRadius(12), Background = Brushes.Transparent, Padding = new Thickness(0), Margin = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, Child = box };
                PadStyleHost.Children.Add(padStyleCard);
            }
            RefreshPadStyleCard();
        }
        catch { }
#pragma warning restore CS0162
    }

    /// <summary>Met à jour la carte avec la manette branchée en ce moment (référence + modèle).</summary>
    void RefreshPadStyleCard()
    {
        try
        {
            var key = FirstPadKey();
            padStyleKey = string.IsNullOrEmpty(key) ? "*" : key;
            var cur = PadProfiles.GetExact(padStyleKey);
            string shown = cur.Name.Length > 0 ? cur.Name : (FirstPadModel() ?? "Manette");          // même nom que celui affiché en bas de Big Picture
            padStyleInfo.Text = string.IsNullOrEmpty(key) ? "Aucune manette détectée : le choix s'appliquera à toutes les manettes." : "Manette détectée : " + shown + "  ·  référence " + key;
            padStyleLoading = true;
            styleCombo.SelectedIndex = Math.Max(0, new[] { "", "xbox", "sony", "nintendo", "sega" }.ToList().IndexOf(cur.Style));
            nameRef.Text = string.IsNullOrEmpty(key) ? cur.Name : shown;
            padStyleLoading = false;
        }
        catch { padStyleLoading = false; }
    }
}
