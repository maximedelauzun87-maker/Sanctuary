using System.IO;

namespace RAWGame;

/// <summary>Extras du jeu modifiables à la main : pastilles masquées (par leur icône) et pastilles ajoutées, par jeu, dans extras_perso.json.</summary>
public partial class MainWindow
{
    sealed class ExtraEdit { public List<string> Hide { get; set; } = new(); public List<string> Add { get; set; } = new(); }
    static string ExtrasEditFile => Path.Combine(Paths.Data, "extras_perso.json");
    Dictionary<string, ExtraEdit> extrasEditCache;

    Dictionary<string, ExtraEdit> ExtrasEdits()
    {
        if (extrasEditCache != null) return extrasEditCache;
        try { extrasEditCache = Json.Read<Dictionary<string, ExtraEdit>>(ExtrasEditFile) ?? new(); } catch { extrasEditCache = new(); }
        return extrasEditCache;
    }

    static string ExtraKey(string part) { var t = (part ?? "").Trim(); int i = t.IndexOf(' '); return i > 0 ? t.Substring(0, i) : t; }

    ExtraEdit ExtrasEditOf(Game g, bool create)
    {
        var m = ExtrasEdits(); var k = g.Id.ToString();
        if (m.TryGetValue(k, out var e)) return e;
        if (!create) return null;
        return m[k] = new ExtraEdit();
    }

    void ExtrasEditSave() { try { Json.Write(ExtrasEditFile, ExtrasEdits()); } catch (Exception ex) { LogAdd("Extras du jeu : " + ex.Message); } }

    /// <summary>Badge des extras avec tes modifications : pastilles masquées retirées, pastilles ajoutées à la fin.</summary>
    internal async Task<(string Text, string Tip, string Links)> ExtrasBadgeAsync(Game g)
    {
        var r = await ExtrasBadgeRawAsync(g);
        var ed = ExtrasEditOf(g, false);
        if (ed == null || (ed.Hide.Count == 0 && ed.Add.Count == 0)) return r;
        var parts = (r.Text ?? "").Split(new[] { "  ·  " }, StringSplitOptions.RemoveEmptyEntries).Where(p => !ed.Hide.Contains(ExtraKey(p))).ToList();
        parts.AddRange(ed.Add);
        return parts.Count == 0 ? (null, r.Tip, r.Links) : (string.Join("  ·  ", parts), r.Tip, r.Links);
    }

    /// <summary>Retire une pastille : une pastille ajoutée à la main est supprimée, une pastille automatique est masquée.</summary>
    internal void ExtrasRemove(Game g, string part)
    {
        var ed = ExtrasEditOf(g, true);
        if (!ed.Add.Remove(part)) { var k = ExtraKey(part); if (k.Length > 0 && !ed.Hide.Contains(k)) ed.Hide.Add(k); }
        ExtrasEditSave();
    }

    internal void ExtrasAddText(Game g, string text)
    {
        text = (text ?? "").Replace("  ·  ", " ").Trim(); if (text.Length == 0) return;
        var ed = ExtrasEditOf(g, true);
        if (!ed.Add.Contains(text)) ed.Add.Add(text);
        ExtrasEditSave();
    }

    internal void ExtrasResetEdits(Game g)
    {
        var m = ExtrasEdits(); if (m.Remove(g.Id.ToString())) ExtrasEditSave();
    }

    internal bool ExtrasHasEdits(Game g) { var ed = ExtrasEditOf(g, false); return ed != null && (ed.Hide.Count > 0 || ed.Add.Count > 0); }
}
