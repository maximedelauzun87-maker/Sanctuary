using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace RAWGame;

/// <summary>Pistolet lumineux Sinden (il se comporte comme une souris) : au lancement d'un jeu de tir émulé, DuckStation (PS1 : GunCon), PCSX2 (PS2 : GunCon 2) et RetroArch (boutons de souris pour le pistolet) sont réglés pour lui ; pour les autres jeux, les manettes normales sont remises. Chaque fichier modifié est sauvegardé avant.</summary>
public partial class MainWindow
{
    static string GunFlagFile => Path.Combine(Paths.Data, "pistolet_actif.txt");
    static bool GunOn => File.Exists(GunFlagFile);

    // ---------------------------------------------------------------- logiciel Sinden lancé avec le jeu
    static string SindenPathFile => Path.Combine(Paths.Data, "sinden_chemin.txt");
    static string SindenOffFile => Path.Combine(Paths.Data, "sinden_auto_off.txt");
    static bool SindenAuto => !File.Exists(SindenOffFile);
    static bool sindenAsked;
    DateTime sindenLast = DateTime.MinValue;

    static bool SindenRunning()
    {
        try { return System.Diagnostics.Process.GetProcessesByName("Lightgun").Length > 0 || System.Diagnostics.Process.GetProcessesByName("LightgunMono").Length > 0; } catch { return false; }
    }

    /// <summary>Chemin du logiciel Sinden (Lightgun.exe) : celui choisi, sinon cherché une fois dans les dossiers habituels (profondeur limitée).</summary>
    static string FindSindenExe()
    {
        try
        {
            if (File.Exists(SindenPathFile)) { var p = File.ReadAllText(SindenPathFile).Trim(); if (File.Exists(p)) return p; }
            var roots = new List<string>();
            foreach (var f in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.UserProfile })
                try { var d = Environment.GetFolderPath(f); if (!string.IsNullOrEmpty(d)) roots.Add(d); } catch { }
            try { var dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"); roots.Add(dl); } catch { }
            foreach (var dr in DriveInfo.GetDrives()) try { if (dr.DriveType == DriveType.Fixed && dr.IsReady) roots.Add(dr.RootDirectory.FullName); } catch { }
            var started = DateTime.Now;
            string Walk(string dir, int depth)
            {
                if (depth > 4 || (DateTime.Now - started).TotalSeconds > 12) return null;
                try
                {
                    var f = Path.Combine(dir, "Lightgun.exe"); if (File.Exists(f)) return f;
                    foreach (var sub in Directory.GetDirectories(dir))
                    {
                        var n = Path.GetFileName(sub).ToLowerInvariant();
                        if (n.StartsWith("$") || n is "windows" or "appdata" or "node_modules" or ".git" or "system volume information") continue;
                        var r = Walk(sub, depth + 1); if (r != null) return r;
                    }
                }
                catch { }
                return null;
            }
            foreach (var r in roots.Distinct()) { var x = Walk(r, 0); if (x != null) { try { File.WriteAllText(SindenPathFile, x); } catch { } return x; } }
        }
        catch { }
        return null;
    }

    /// <summary>Au lancement d'un jeu de pistolet : démarre le logiciel Sinden s'il n'est pas déjà ouvert (en tâche de fond, sans bloquer le lancement).</summary>
    void StartSindenIfNeeded(Game g)
    {
        try
        {
            if (g == null) return;
            if ((DateTime.Now - sindenLast).TotalSeconds < 8) return;          // deux chemins de lancement pour un même clic
            string full = g.Name; try { var ee = EmuEntryOf(g); if (ee != null) full += " " + ee.Title + " " + Path.GetFileNameWithoutExtension(ee.Path); } catch { }
            if (!GunOn) { LogAdd("Sinden : option pistolet coupée dans Réglages > Contrôleurs, logiciel non lancé."); return; }
            if (!SindenAuto) return;
            if (!IsGunGame(full)) { LogAdd("Sinden : « " + g.Name + " » n'est pas reconnu comme jeu de pistolet (ajoute son nom dans pistolet_jeux.txt)."); return; }
            sindenLast = DateTime.Now;
            _ = Task.Run(() =>
            {
                try
                {
                    if (SindenRunning()) return;
                    var exe = FindSindenExe();
                    if (exe == null)
                    {
                        if (!sindenAsked) { sindenAsked = true; Dispatcher.BeginInvoke(new Action(() => SetStatus("🔫 Logiciel Sinden introuvable : choisis Lightgun.exe dans Réglages > Contrôleurs > Pistolet Sinden."))); }
                        return;
                    }
                    var psi = new System.Diagnostics.ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe), UseShellExecute = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Minimized };
                    System.Diagnostics.Process.Start(psi);
                    Dispatcher.BeginInvoke(new Action(() => { LogAdd("Sinden : logiciel lancé (" + exe + ")"); SetStatus("🔫 Logiciel Sinden lancé."); }));
                }
                catch (Exception ex) { Dispatcher.BeginInvoke(new Action(() => LogAdd("Sinden : lancement impossible : " + ex.Message))); }
            });
        }
        catch { }
    }
    static void GunSetOn(bool on) { try { if (on) File.WriteAllText(GunFlagFile, DateTime.Now.ToString("s")); else File.Delete(GunFlagFile); } catch { } }

    /// <summary>Jeux de tir connus (PS1, PS2, PC). Tu peux en ajouter dans pistolet_jeux.txt du dossier de données : un nom (ou un morceau de nom) par ligne.</summary>
    static readonly Regex GunGameRx = new(@"super scope|scope 6|battle clash|metal combat|x-zone|bazooka blitz|yoshi's safari|t2 the arcade|lethal enforcers|time crisis|crisis zone|point blank|crypt killer|die hard trilogy|elemental gearbolt|resident evil (survivor|dead aim|gun)|gun survivor|gunfighter|area 51|maximum force|judge dredd|lethal enforcers|project horned owl|rescue shot|moorhuhn|vampire night|ninja assault|dino stalker|gunvari|silent scope|house of the dead|blue estate|operation wolf|virtua cop|ghost squad|police 911|gun blade|jurassic park.*(lost world|arcade)|starship troopers|time crisis|g-?con", RegexOptions.IgnoreCase);

    static bool IsGunGame(string title)
    {
        if (string.IsNullOrWhiteSpace(title)) return false;
        if (GunGameRx.IsMatch(title)) return true;
        try
        {
            var f = Path.Combine(Paths.Data, "pistolet_jeux.txt");
            if (File.Exists(f)) foreach (var l in File.ReadAllLines(f)) { var s = l.Trim(); if (s.Length > 2 && !s.StartsWith("#") && title.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true; }
        }
        catch { }
        return false;
    }

    static void EmuIniPaths(string exe, bool ps2, out string cfgDir, out string ini)
    {
        var dir = Path.GetDirectoryName(exe);
        if (ps2)
        {
            bool portable = File.Exists(Path.Combine(dir, "portable.ini")) || File.Exists(Path.Combine(dir, "portable.txt"));
            cfgDir = portable ? Path.Combine(dir, "inis") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2", "inis");
            ini = Path.Combine(cfgDir, "PCSX2.ini");
        }
        else
        {
            bool portable = File.Exists(Path.Combine(dir, "portable.txt")) || File.Exists(Path.Combine(dir, "settings.ini"));
            cfgDir = portable ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DuckStation");
            ini = Path.Combine(cfgDir, "settings.ini");
        }
    }

    static string RemoveIniSection(string t, string section)
    {
        var rx = new Regex(@"^\[" + Regex.Escape(section) + @"\][ \t]*\n(?:(?!\[).*\n?)*", RegexOptions.Multiline);
        return rx.Replace(t, "", 1);
    }

    static string ReplaceIniSection(string t, string section, string block)
    {
        var rx = new Regex(@"^\[" + Regex.Escape(section) + @"\][ \t]*\n(?:(?!\[).*\n?)*", RegexOptions.Multiline);
        var m = rx.Match(t);
        if (m.Success) return t.Remove(m.Index, m.Length).Insert(m.Index, block);
        return t + (t.Length > 0 && !t.EndsWith("\n") ? "\n" : "") + block;
    }

    /// <summary>Avant le lancement d'un jeu PS1 / PS2 : pistolet réglé pour un jeu de tir, manettes normales remises pour les autres. Ne fait rien si le mode pistolet est coupé et que Sanctuary n'a rien changé.</summary>
    void PrepareGunFor(EmuEntry entry, string exe, Game g)
    {
        try
        {
            bool ps2 = entry.Console == "ps2";
            if (Process.GetProcesses().Any(p => { try { return p.ProcessName.StartsWith(ps2 ? "pcsx2" : "duckstation", StringComparison.OrdinalIgnoreCase); } catch { return false; } })) return;          // émulateur ouvert : il réécrirait son fichier
            string title = g.Name + " " + entry.Title + " " + Path.GetFileNameWithoutExtension(entry.Path);
            bool want = GunOn && IsGunGame(title);
            EmuIniPaths(exe, ps2, out var cfgDir, out var ini);
            var marker = Path.Combine(cfgDir, "sanctuary_gun.txt");
            bool ours = File.Exists(marker);
            if (!want && !ours) return;
            var raw = File.Exists(ini) ? File.ReadAllText(ini) : "";
            bool crlf = raw.Contains("\r\n");
            var t = raw.Replace("\r\n", "\n");
            if (want)
            {
                Directory.CreateDirectory(cfgDir);
                if (raw.Length > 0 && !File.Exists(ini + ".sanctuary_gun.bak")) File.Copy(ini, ini + ".sanctuary_gun.bak", true);
                if (ps2)
                {
                    t = DuckSetIni(t, "InputSources", "Mouse", "true");
                    t = ReplaceIniSection(t, "USB1", "[USB1]\nType = guncon2\nguncon2_Trigger = Pointer-0/LeftButton\nguncon2_ShootOffscreen = Pointer-0/RightButton\nguncon2_Recalibrate = Pointer-0/MiddleButton\n");
                }
                else
                    t = ReplaceIniSection(t, "Pad1", "[Pad1]\nType = GunCon\nTrigger = Pointer-0/LeftButton\nShootOffscreen = Pointer-0/RightButton\nA = Pointer-0/MiddleButton\nCrosshairScale = 0.0000\n");
                File.WriteAllText(ini, crlf ? t.Replace("\n", "\r\n") : t);
                File.WriteAllText(marker, DateTime.Now.ToString("s"));
                LogAdd((ps2 ? "PCSX2" : "DuckStation") + " : réglé pour le pistolet (" + g.Name + ").");
            }
            else
            {
                if (ps2) { if (Regex.IsMatch(t, @"^guncon2_", RegexOptions.Multiline)) t = RemoveIniSection(t, "USB1"); }
                else if (Regex.IsMatch(t, @"^\[Pad1\][ \t]*\n(?:(?!\[).*\n?)*?^Type\s*=\s*GunCon\s*$", RegexOptions.Multiline)) t = RemoveIniSection(t, "Pad1");          // les manettes normales sont recréées juste après (PrepareEmuPads)
                File.WriteAllText(ini, crlf ? t.Replace("\n", "\r\n") : t);
                try { File.Delete(marker); } catch { }
                LogAdd((ps2 ? "PCSX2" : "DuckStation") + " : pistolet retiré, manettes normales remises.");
            }
        }
        catch (Exception ex) { LogAdd("Pistolet : réglage de l'émulateur impossible (" + ex.Message + ")"); }
    }

    static readonly (string Key, string Val)[] RetroGunKeys = { ("input_player1_gun_trigger_mbtn", "1"), ("input_player1_gun_offscreen_shot_mbtn", "1"), ("input_player1_gun_aux_b_mbtn", "2"), ("input_player1_gun_aux_a_mbtn", "3"), ("input_player2_gun_trigger_mbtn", "1"), ("input_player2_gun_offscreen_shot_mbtn", "1"), ("input_player2_gun_aux_b_mbtn", "2"), ("input_player2_gun_aux_a_mbtn", "3"), ("input_player2_gun_aux_b", "t"), ("input_player2_gun_start", "enter"), ("input_player1_gun_aux_b", "t"), ("input_player1_gun_start", "enter"), ("input_player1_mouse_index", "0"), ("input_player2_mouse_index", "0") };

    /// <summary>RetroArch : clic gauche = gâchette, clic droit = tir hors écran / rechargement, clic molette = bouton A du pistolet (réglé une fois ; sans effet pour les manettes). Le type de manette « Lightgun » du jeu se choisit dans RetroArch (Contrôles du jeu).</summary>
    void PrepareGunRetro(string exe)
    {
        try
        {
            if (!GunOn) return;
            var dir = Path.GetDirectoryName(exe);
            var marker = Path.Combine(dir, "sanctuary_gun.txt");
            if (File.Exists(marker) && File.ReadAllText(marker).Contains("v5")) return;
            if (Process.GetProcessesByName("retroarch").Length > 0) return;
            var rcfg = Path.Combine(dir, "retroarch.cfg");
            if (!File.Exists(rcfg)) return;
            if (!File.Exists(rcfg + ".sanctuary_gun.bak")) File.Copy(rcfg, rcfg + ".sanctuary_gun.bak", true);
            foreach (var (k, v) in RetroGunKeys) SetCfgLine(rcfg, k, v);
            File.WriteAllText(marker, "v5 " + DateTime.Now.ToString("s"));
            LogAdd("RetroArch : boutons du pistolet réglés (clic gauche = gâchette, clic droit = hors écran).");
        }
        catch { }
    }

    static string RetroCoreDir(string core) => core switch { "snes9x" => "Snes9x", "mupen64plus_next" => "Mupen64Plus-Next", "genesis_plus_gx" => "Genesis Plus GX", "mednafen_saturn" => "Beetle Saturn", "flycast" => "Flycast", "nestopia" => "Nestopia", "fbneo" => "FinalBurn Neo", "mednafen_pce_fast" => "Beetle PCE Fast", _ => null };

    /// <summary>RetroArch, par jeu : pour un jeu de tir connu, écrit un fichier de remappage qui met le joueur 1 en « pistolet » (type 4). Pour un autre jeu, retire le fichier que Sanctuary avait écrit.</summary>
    void PrepareGunRetroGame(string exe, EmuEntry entry, Game g)
    {
        try
        {
            var coreDir = RetroCoreDir(RetroCoreOf(entry.Console)); if (coreDir == null) return;
            var rom = Path.GetFileNameWithoutExtension(entry.Path);
            var dir = Path.Combine(Path.GetDirectoryName(exe), "config", "remaps", coreDir);
            var rmp = Path.Combine(dir, rom + ".rmp");
            bool want = GunOn && IsGunGame(g.Name + " " + entry.Title + " " + rom);
            if (want)
            {
                if (File.Exists(rmp) && !File.ReadAllText(rmp).StartsWith("# Sanctuary pistolet")) return;          // un remappage à toi : on n'y touche pas
                Directory.CreateDirectory(dir);
                File.WriteAllText(rmp, "# Sanctuary pistolet\r\ninput_libretro_device_p" + (entry.Console == "snes" ? "2" : "1") + " = \"4\"\r\n");
                LogAdd("RetroArch : " + g.Name + " en mode pistolet.");
            }
            else if (File.Exists(rmp) && File.ReadAllText(rmp).StartsWith("# Sanctuary pistolet")) File.Delete(rmp);
        }
        catch { }
    }

    /// <summary>Remet tout comme avant : DuckStation et PCSX2 retrouvent leurs manettes normales, RetroArch perd les boutons du pistolet.</summary>
    string GunRestoreAll()
    {
        var done = new List<string>();
        try
        {
            foreach (var c in new[] { "ps1", "ps2" })
            {
                var exe = EmuExeFor(c); if (exe == null) continue;
                bool ps2 = c == "ps2";
                EmuIniPaths(exe, ps2, out var cfgDir, out var ini);
                var marker = Path.Combine(cfgDir, "sanctuary_gun.txt");
                if (!File.Exists(marker) || !File.Exists(ini)) continue;
                if (Process.GetProcesses().Any(p => { try { return p.ProcessName.StartsWith(ps2 ? "pcsx2" : "duckstation", StringComparison.OrdinalIgnoreCase); } catch { return false; } })) { done.Add((ps2 ? "PCSX2" : "DuckStation") + " est ouvert : ferme-le puis réessaie"); continue; }
                var raw = File.ReadAllText(ini); bool crlf = raw.Contains("\r\n"); var t = raw.Replace("\r\n", "\n");
                t = ps2 ? RemoveIniSection(t, "USB1") : RemoveIniSection(t, "Pad1");
                File.WriteAllText(ini, crlf ? t.Replace("\n", "\r\n") : t);
                File.Delete(marker);
                done.Add(ps2 ? "PCSX2" : "DuckStation");
            }
            var rdef = Emulators.All.FirstOrDefault(d => d.Exes.Length > 0 && d.Exes[0] == "retroarch.exe");
            var rexe = rdef == null ? null : EmuExeFor(rdef.Key);
            if (rexe != null)
            {
                var dir = Path.GetDirectoryName(rexe); var marker = Path.Combine(dir, "sanctuary_gun.txt"); var rcfg = Path.Combine(dir, "retroarch.cfg");
                if (File.Exists(marker) && File.Exists(rcfg) && Process.GetProcessesByName("retroarch").Length == 0)
                {
                    foreach (var (k, _) in RetroGunKeys) SetCfgLine(rcfg, k, k.EndsWith("mouse_index") ? (k.Contains("player1") ? "0" : "1") : "nul");
                    File.Delete(marker); done.Add("RetroArch");
                    try { foreach (var f in Directory.EnumerateFiles(Path.Combine(dir, "config", "remaps"), "*.rmp", SearchOption.AllDirectories)) if (File.ReadAllText(f).StartsWith("# Sanctuary pistolet")) File.Delete(f); } catch { }
                }
            }
        }
        catch (Exception ex) { return "Impossible de tout remettre : " + ex.Message; }
        return done.Count == 0 ? "Rien à remettre : Sanctuary n'a rien changé pour le pistolet." : "Remis comme avant : " + string.Join(", ", done) + ".";
    }

    /// <summary>Jeux de tir trouvés dans ta bibliothèque et tes ROM : (nom, plateforme).</summary>
    List<(string Name, string Plat)> GunGamesList()
    {
        var res = new List<(string, string)>(); var seen = new HashSet<string>();
        try
        {
            foreach (var e in emuCache.Entries.ToList())
            {
                var name = e.Game?.Name ?? e.Title; if (string.IsNullOrWhiteSpace(name)) continue;
                if (!IsGunGame(name + " " + e.Title + " " + Path.GetFileNameWithoutExtension(e.Path ?? ""))) continue;
                if (seen.Add(NormName(name))) res.Add((name, Emulators.Of(e.Console)?.Label ?? e.Console));
            }
            List<Game> libGames; lock (lib.Lock) libGames = lib.Games.Values.ToList();
            foreach (var g in libGames)
                if (IsGunGame(g.Name) && seen.Add(NormName(g.Name))) res.Add((g.Name, "PC"));
        }
        catch { }
        return res.OrderBy(x => x.Item2).ThenBy(x => x.Item1).ToList();
    }

    void ShowGunGames()
    {
        var list = GunGamesList();
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(18) };
        if (list.Count == 0) tb.Text = "Aucun jeu de tir connu trouvé dans ta bibliothèque ni dans tes ROM.\n\nTu peux en ajouter à la main : crée le fichier pistolet_jeux.txt dans le dossier de données de Sanctuary, un nom (ou un morceau de nom) par ligne.";
        else
        {
            var sb = new System.Text.StringBuilder();
            foreach (var grp in list.GroupBy(x => x.Plat)) { sb.AppendLine(grp.Key.ToUpperInvariant() + "  (" + grp.Count() + ")"); foreach (var x in grp) sb.AppendLine("   •  " + x.Name); sb.AppendLine(); }
            tb.Text = sb.ToString().TrimEnd();
        }
        var w = new Window { Title = "Mes jeux compatibles pistolet", Width = 560, Height = 520, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = new SolidColorBrush(Color.FromRgb(18, 20, 30)), Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = tb } };
        w.ShowDialog();
    }

    StackPanel gunCard;

    /// <summary>Bloc « Pistolet Sinden » de Paramètres > Contrôleurs.</summary>
    void EnsureGunCard()
    {
        try
        {
            if (gunCard != null || GunHost == null) return;
            var box = new StackPanel();
            TextBlock Hint(string txt, Thickness m) { var h = new TextBlock { Text = txt, TextWrapping = TextWrapping.Wrap, Margin = m }; try { h.Style = (Style)FindResource("Hint"); } catch { h.Foreground = Res("MutedBrush"); h.FontSize = 12; } return h; }
            box.Children.Add(Hint("Le Sinden se comporte comme une souris. Au lancement d'un jeu de tir connu, Sanctuary règle l'émulateur pour lui : clic gauche = gâchette, clic droit = deuxième bouton (Turbo / hors écran), clic molette = bouton A. Pour les autres jeux, tes manettes normales sont remises toutes seules. Chaque fichier modifié est sauvegardé (.sanctuary_gun.bak).", new Thickness(0, 0, 0, 10)));
            var on = new CheckBox { Content = "Régler les émulateurs pour le pistolet quand je lance un jeu de tir", IsChecked = GunOn, Margin = new Thickness(0, 0, 0, 8) };
            on.Click += (_, _) => { GunSetOn(on.IsChecked == true); SetStatus(on.IsChecked == true ? "Pistolet : les jeux de tir seront réglés au lancement." : "Pistolet coupé : au prochain jeu, tes manettes normales sont remises."); };
            box.Children.Add(on);
            var auto = new CheckBox { Content = "Lancer aussi le logiciel Sinden (Lightgun.exe) avec ces jeux", IsChecked = SindenAuto, Margin = new Thickness(0, 0, 0, 8) };
            auto.Click += (_, _) => { try { if (auto.IsChecked == true) File.Delete(SindenOffFile); else File.WriteAllText(SindenOffFile, "1"); } catch { } };
            box.Children.Add(auto);
            string St(string console, string label) { string p = null; try { p = EmuExeFor(console); } catch { } return (p != null ? "✔  " : "✖  ") + label + (p != null ? "" : " : pas trouvé"); }
            var rdef = Emulators.All.FirstOrDefault(d => d.Exes.Length > 0 && d.Exes[0] == "retroarch.exe");
            var rows = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            foreach (var s in new[] { St("ps1", "DuckStation (PS1, GunCon)"), St("ps2", "PCSX2 (PS2, GunCon 2)"), rdef == null ? "✖  RetroArch" : St(rdef.Key, "RetroArch (SNES, NES, Mega Drive…, réglé par jeu)"), "ℹ  PC / Steam : le Sinden fait déjà office de souris, rien à régler" })
                rows.Children.Add(new TextBlock { Text = s, Foreground = Res("TextBrush"), FontSize = 13, Margin = new Thickness(0, 1, 0, 1) });
            box.Children.Add(rows);
            var btns = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
            var b1 = new Button { Content = "Voir mes jeux compatibles", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6) }; b1.Click += (_, _) => ShowGunGames();
            var b2 = new Button { Content = "Tout remettre comme avant", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6) }; b2.Click += (_, _) => SetStatus(GunRestoreAll());
            var b3 = new Button { Content = "Choisir le logiciel Sinden…", Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 0, 8, 6), ToolTip = "Sélectionne Lightgun.exe (le logiciel du pistolet). Sinon Sanctuary le cherche seul dans les dossiers habituels." };
            b3.Click += (_, _) =>
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Logiciel Sinden (Lightgun.exe)", Filter = "Lightgun.exe|Lightgun*.exe|Programmes|*.exe" };
                if (dlg.ShowDialog(this) == true) { try { File.WriteAllText(SindenPathFile, dlg.FileName); sindenAsked = false; SetStatus("🔫 Logiciel Sinden : " + dlg.FileName); } catch { } }
            };
            btns.Children.Add(b1); btns.Children.Add(b2); btns.Children.Add(b3); box.Children.Add(btns);
            box.Children.Add(Hint("Dans le logiciel Sinden : gâchette = MouseLeft, bouton avant gauche = MouseRight (Turbo), bordure assez épaisse et toujours visible sur l'image.", new Thickness(0)));
            gunCard = box; GunHost.Children.Add(box);
        }
        catch { }
    }
}
