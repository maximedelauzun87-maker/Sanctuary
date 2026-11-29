using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;

namespace RAWGame;

/// <summary>Lit « Ma bibliothèque > Mes jeux » de l'application Xbox (accessibilité Windows, comme Rockstar) et garde les jeux marqués « Propriétaire ».</summary>
public partial class MainWindow
{
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);

    bool xboxScanBusy;

    async void XboxScan_Click(object sender, RoutedEventArgs e)
    {
        if (xboxScanBusy) return;
        xboxScanBusy = true; XboxScanBtn.IsEnabled = false;
        try
        {
            XboxOwnedLabel.Text = "Lecture de l'app Xbox… ne touche pas à la souris (1 à 2 minutes).";
            var cloud = new HashSet<string>();
            var titles = await Task.Run(() => XboxAppScan(m => Dispatcher.InvokeAsync(() => XboxOwnedLabel.Text = m), cloud));
            try { Json.Write(XboxCloudFile, cloud.ToList()); } catch { }
            LogAdd($"Xbox (lecture app) : {cloud.Count} jeux compatibles cloud (icône nuage).");
            xboxCloudSet = null; xboxCloudLoaded = false; platKeyMap = null; RefreshLibrary();          // les nuages sur les jaquettes se mettent à jour
            if (titles.Count == 0) { XboxOwnedLabel.Text = "✖ Aucun jeu « Propriétaire » lu. Ouvre l'app Xbox > Ma bibliothèque > Mes jeux, puis réessaie (voir le Journal)."; return; }
            // « que ces jeux-là » : seulement ceux installables sur PC (version Windows chez Microsoft) ; les autres (console seulement) sont écartés
            XboxOwnedLabel.Text = $"{titles.Count} jeux lus, on ne garde que ceux installables sur PC…";
            var keep = new List<string>(); int dropped = 0;
            // jeux à garder quoi qu'en dise le catalogue Microsoft : fichier xbox_force.txt (un titre par ligne) dans le dossier de données de Sanctuary
            var forceFile = Path.Combine(Paths.Data, "xbox_force.txt");
            try { if (!File.Exists(forceFile)) File.WriteAllText(forceFile, "Just Cause 4\r\n"); } catch { }
            var force = new List<string>(); try { force = File.ReadAllLines(forceFile).Select(x => x.Trim()).Where(x => x.Length > 1).ToList(); } catch { }
            var forceKeys = force.Select(NormName).ToHashSet();
            foreach (var t in titles)
            {
                if (forceKeys.Contains(NormName(t))) { keep.Add(t); continue; }
                var ok = await XboxPcTitleOkAsync(t);
                if (ok == false) { dropped++; LogAdd("Xbox (lecture app) : « " + t + " » écarté (le catalogue Microsoft n'a pas de version Windows)."); continue; }          // écarté seulement si Microsoft dit « pas de version Windows » ; réponse inconnue = gardé
                keep.Add(t);
                await Task.Delay(250);
            }
            foreach (var ft in force) if (!keep.Any(k => NormName(k) == NormName(ft))) keep.Add(ft);          // titres forcés, même si l'app Xbox ne les a pas listés
            try { Json.Write(XboxPcOkFile, xboxPcOk); } catch { }
            LogAdd($"Xbox (lecture app) : {keep.Count} jeux PC gardés, {dropped} jeux non Windows écartés (console seulement ou non confirmés).");
            if (keep.Count == 0) { XboxOwnedLabel.Text = "✖ Aucun jeu installable sur PC parmi les jeux lus."; return; }
            await XboxOwnedAsync(keep);
        }
        catch (Exception ex) { LogAdd("Xbox (lecture app) : " + ex.Message); XboxOwnedLabel.Text = "✖ " + ex.Message; }
        finally { xboxScanBusy = false; XboxScanBtn.IsEnabled = true; }
    }

    /// <summary>Titres à garder quoi qu'en dise le catalogue Microsoft (xbox_force.txt, un titre par ligne).</summary>
    HashSet<string> XboxForceKeys()
    {
        try { var p = Path.Combine(Paths.Data, "xbox_force.txt"); if (File.Exists(p)) return File.ReadAllLines(p).Select(x => x.Trim()).Where(x => x.Length > 1).Select(NormName).ToHashSet(); } catch { }
        return new HashSet<string>();
    }

    static string XboxCloudFile => Path.Combine(Paths.Data, "xbox_cloud.json");
    HashSet<string> xboxCloudSet; bool xboxCloudLoaded;

    /// <summary>Le jeu est-il jouable en cloud ? Vrai si l'app Xbox n'a pas encore été lue (pas d'information) ou si la lecture a vu l'icône nuage sur sa tuile.</summary>
    internal bool XboxCloudOk(Game g) => false;          // Xbox Cloud retiré

    List<string> XboxAppScan(Action<string> say, HashSet<string> cloud)
    {
        var owned = new List<string>(); var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // 1. l'application Xbox doit être lancée (sinon on la démarre)
        Process pr = null;
        for (int t = 0; t < 30 && pr == null; t++)
        {
            pr = Process.GetProcessesByName("XboxPcApp").Concat(Process.GetProcessesByName("GamingApp")).FirstOrDefault(p => p.MainWindowHandle != IntPtr.Zero);
            if (pr == null)
            {
                if (t == 0) { say("Ouverture de l'app Xbox…"); try { Process.Start(new ProcessStartInfo("xbox:") { UseShellExecute = true }); } catch { } }
                Thread.Sleep(1000);
            }
        }
        if (pr == null) throw new Exception("L'application Xbox est introuvable ou ne s'est pas ouverte.");
        var h = pr.MainWindowHandle;
        ShowWindow(h, 9); SetForegroundWindow(h); Thread.Sleep(1200);
        var win = AutomationElement.FromHandle(h);
        var rc = win.Current.BoundingRectangle;
        if (rc.IsEmpty) throw new Exception("Fenêtre Xbox illisible (réduite ?).");
        int cx = (int)(rc.Left + rc.Width * 0.6), cy = (int)(rc.Top + rc.Height * 0.6);
        var cloudRx = new Regex(@"cloud|nuage|stream|diffus", RegexOptions.IgnoreCase);
        var ownedRx = new Regex(@"^\s*(Propri[eé]taire|Owned)\s*$", RegexOptions.IgnoreCase);

        void Wheel(int notches) { SetCursorPos(cx, cy); mouse_event(MOUSEEVENTF_WHEEL, 0, 0, notches * 120, UIntPtr.Zero); }
        say("Retour en haut de la bibliothèque…");
        for (int i = 0; i < 25; i++) { Wheel(10); Thread.Sleep(80); }
        Thread.Sleep(800);

        int idle = 0, round = 0;
        while (idle < 4 && round++ < 120)
        {
            var texts = new List<string>(); var marks = new List<string>();          // marks : nom + identifiant de chaque élément (icône nuage ?) en parallèle des textes
            try
            {
                foreach (AutomationElement el in win.FindAll(TreeScope.Descendants, System.Windows.Automation.Condition.TrueCondition))
                {
                    string n, id, ct; try { n = el.Current.Name ?? ""; id = el.Current.AutomationId ?? ""; ct = el.Current.ControlType.ProgrammaticName ?? ""; } catch { continue; }
                    if (ct.EndsWith("Text", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(n)) { texts.Add(n.Trim()); marks.Add(""); }
                    else if (cloudRx.IsMatch(n) || cloudRx.IsMatch(id)) { if (marks.Count > 0) marks[marks.Count - 1] += " cloud"; else { texts.Add(""); marks.Add(" cloud"); } }
                    if (round == 1 && !ct.EndsWith("Text", StringComparison.OrdinalIgnoreCase) && cloudRx.IsMatch(n + " " + id)) LogAdd($"Xbox (lecture app) : élément cloud « {n} » / {id} ({ct})");
                }
            }
            catch (Exception ex) { LogAdd("Xbox (lecture app) : " + ex.Message); }
            if (round == 1) LogAdd($"Xbox (lecture app) : {texts.Count} textes lus, exemple : " + string.Join(" | ", texts.Skip(10).Take(12)));
            int before = owned.Count;
            int tileStart = 0;
            for (int i = 2; i < texts.Count; i++)
                if (ownedRx.IsMatch(texts[i]))
                {
                    var title = CleanGamePassTitle(texts[i - 2]);          // tuile : titre, éditeur, « Propriétaire »
                    bool isCloud = false; for (int k = Math.Max(0, i - 3); k <= Math.Min(marks.Count - 1, i + 1); k++) if (marks[k].Length > 0) isCloud = true;          // icône nuage sur la tuile
                    if (title.Length > 1) { if (seen.Add(NormName(title))) owned.Add(title); if (isCloud) cloud.Add(NormName(title)); }
                    tileStart = i + 1;
                }
            idle = owned.Count == before ? idle + 1 : 0;
            say($"{owned.Count} jeux « Propriétaire » lus…");
            Wheel(-4); Thread.Sleep(700);
        }
        LogAdd($"Xbox (lecture app) : {owned.Count} jeux : " + string.Join(", ", owned));
        return owned;
    }
}
