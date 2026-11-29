using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>Connexion à Amazon Prime Gaming : la page gaming.amazon.com s'ouvre (la connexion est mémorisée), les jeux offerts du moment sont lus automatiquement et envoyés dans « Jeux gratuits ».</summary>
public class PrimeLoginWindow : Window
{
    // lit les cartes des jeux offerts (pas le butin des jeux) sur la page Prime Gaming
    // onglet « Récupérez des jeux » : chaque carte a un titre et un bouton (Récupérer le jeu / Récupéré + Comment jouer / Jouer)
    const string ScrapeNew = @"(()=>{
const out=[],seen=new Set();
const abs=u=>{try{return new URL(u,location.href).href}catch(e){return ''}};
const BTN=/^(récupérer le jeu|récupéré|comment jouer|jouer|claim game|claimed|how to play|play|obtenir le jeu|get game)$/i;
for(const b of document.querySelectorAll('button,a,[role=button]')){
  const bt=(b.innerText||'').replace(/^\W+/,'').trim(); if(!BTN.test(bt)) continue;
  if(/^(jouer|play)$/i.test(bt)) continue;          // bouton « Jouer » seul : jeu à lancer, pas à récupérer
  let c=b; for(let i=0;i<8&&c;i++){ c=c.parentElement; if(c&&c!==document.body&&c.querySelector('img')) break; }
  if(!c||c===document.body) continue;
  const lines=(c.innerText||'').split('\n').map(x=>x.trim()).filter(Boolean);
  if(lines.length>8||lines.length<1) continue;
  if(/play now|jouer maintenant|\bluna\b|cloud/i.test(c.innerText||'')) continue;
  if(!lines.some(x=>/^\W*(récupérer le jeu|récupéré|claim game|claimed)\W*$/i.test(x))) continue;      // il faut un bouton Récupérer / Récupéré
  const title=lines.find(x=>!BTN.test(x.replace(/^\W+/,''))&&!/^(récupéré|claimed|tous|all)$/i.test(x.replace(/^\W+/,'')));
  if(!title||seen.has(title)) continue; seen.add(title);
  let img='',best=-1; const ok=u=>u&&!/^data:|\.svg(\?|$)|sprite|placeholder|blank|logo/i.test(u);
  for(const m of c.querySelectorAll('img')){ const w=m.naturalWidth||m.width||0;
    let cand=[m.currentSrc,m.src,m.getAttribute('data-src'),m.getAttribute('data-lazy-src')];
    const ss=m.getAttribute('srcset')||m.getAttribute('data-srcset'); if(ss) cand.unshift(ss.split(',').pop().trim().split(' ')[0]);
    const u=cand.map(x=>x?abs(x):'').find(ok); if(u&&w>=best){best=w;img=u;} }
  if(!img){ for(const e of [c,...c.querySelectorAll('*')]){ const bg=getComputedStyle(e).backgroundImage||''; const mm=bg.match(/url\([""']?([^""')]+)/); if(mm&&ok(mm[1])){img=abs(mm[1]);break;} } }
  const a=c.querySelector('a[href]');
  out.push({t:title,i:img,u:a?abs(a.getAttribute('href')):location.href,e:''});
}
return JSON.stringify(out);
})()";

    // ouvre l'onglet « Récupérez des jeux » (une seule fois suffit, recliquer ne gêne pas)
    const string OpenTab = @"(()=>{for(const t of document.querySelectorAll('[role=tab],button,a')){const x=(t.innerText||'').trim();if(/^(récupérez des jeux|claim games|jeux à récupérer)$/i.test(x)){if(t.getAttribute('aria-selected')!=='true')t.click();return 1;}}return 0;})()";

    const string Scrape = "(()=>{const r=JSON.parse(" + ScrapeNew + ");if(r.length)return JSON.stringify(r);return " + ScrapeOld + ";})()";

    const string ScrapeOld = @"(()=>{
const out=[],seen=new Set();
const abs=u=>{try{return new URL(u,location.href).href}catch(e){return ''}};
const lists=[...document.querySelectorAll('[data-a-target^=""offer-list""]')].filter(l=>!/LOOT|DLC|LUNA/i.test(l.getAttribute('data-a-target')||''));
for(const l of lists){
  for(const c of l.querySelectorAll('[class*=""item-card""], .tw-card')){
    const t=(c.querySelector('[class*=""item-card-details__body__primary""]')||c.querySelector('h3,h2,[class*=""title""]')||{}).textContent||(c.querySelector('img')||{}).alt||'';
    const title=t.trim(); if(!title||seen.has(title)) continue;
    if(/play now|jouer maintenant|\bluna\b|cloud/i.test(c.innerText||'')) continue;          // jeux Luna à jouer en streaming : pas des jeux à récupérer
    seen.add(title);
    const im=c.querySelector('img'); const a=c.querySelector('a[href]');
    out.push({t:title,i:im?abs(im.currentSrc||im.src):'',u:a?abs(a.getAttribute('href')):location.href,e:''});
  }
}
if(!out.length){ for(const a of document.querySelectorAll('a[href*=""/games/""], a[href*=""/dp/""]')){
  const im=a.querySelector('img'); const title=((im&&im.alt)||a.getAttribute('aria-label')||'').trim(); if(!title||seen.has(title)) continue;
  if(/play now|jouer maintenant|\bluna\b|cloud/i.test((a.closest('[class*=""card""]')||a).innerText||'')) continue; seen.add(title);
  out.push({t:title,i:im?abs(im.currentSrc||im.src):'',u:abs(a.getAttribute('href')),e:''}); } }
return JSON.stringify(out);
})()";

    readonly WebView2 wv = new();
    readonly TextBlock info = new() { Foreground = Brushes.White, FontSize = 14, Margin = new Thickness(14, 10, 14, 10), TextWrapping = TextWrapping.Wrap };
    readonly MainWindow main;
    bool done;

    public PrimeLoginWindow(MainWindow main, bool silent = false)
    {
        this.main = main; if (!silent) { Owner = main; Topmost = true; }
        if (silent) { ShowInTaskbar = false; WindowStartupLocation = WindowStartupLocation.Manual; Left = -32000; Top = -32000; ShowActivated = false; }
        Title = "Prime Gaming — connexion Amazon";
        Width = 1100; Height = 780; if (!silent) WindowStartupLocation = WindowStartupLocation.CenterOwner;
        if (silent) Loaded += async (_, _) => { await Task.Delay(45000); if (!done) Close(); };          // lecture discrète : si Amazon demande de se connecter, on abandonne
        Background = new SolidColorBrush(Color.FromRgb(0x0e, 0x13, 0x20));
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        info.Text = "Connecte-toi à ton compte Amazon : tes jeux Prime Gaming du moment sont récupérés automatiquement dans « Jeux gratuits ».";
        Grid.SetRow(info, 0); grid.Children.Add(info);
        Grid.SetRow(wv, 1); grid.Children.Add(wv);
        Content = grid;
        Loaded += async (_, _) => await InitAsync();
    }

    /// <summary>Rend durables les cookies de session Amazon (60 jours) pour ne plus avoir à se reconnecter à Prime Gaming.</summary>
    async Task KeepSessionAsync()
    {
        try
        {
            var cm = wv.CoreWebView2?.CookieManager; if (cm == null) return;
            var all = await cm.GetCookiesAsync(null);
            foreach (var c in all)
            {
                if (!c.Domain.Contains("amazon", StringComparison.OrdinalIgnoreCase) || !c.IsSession) continue;
                c.Expires = DateTime.UtcNow.AddDays(60);
                cm.AddOrUpdateCookie(c);
            }
        }
        catch { }
    }

    async Task InitAsync()
    {
        try
        {
            var env = await WebEnv.GetAsync();
            await wv.EnsureCoreWebView2Async(env);
            wv.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; wv.CoreWebView2.Navigate(e.Uri); };
            // rester connecté : les cookies de session Amazon (qui disparaissent à la fermeture) deviennent durables, et « Garder ma session ouverte » est coché
            wv.CoreWebView2.NavigationCompleted += async (_, _) =>
            {
                try { await wv.CoreWebView2.ExecuteScriptAsync("(function(){var c=document.querySelector('input[name=rememberMe]');if(c&&!c.checked)c.click();})()"); } catch { }
                await KeepSessionAsync();
            };
            // Prime Gaming est désormais hébergé sur luna.amazon.<pays>/claims/home (onglet « Récupérez des jeux »)
            var lang = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            var dom = lang switch { "fr" => "fr", "de" => "de", "es" => "es", "it" => "it", _ => System.Globalization.CultureInfo.CurrentCulture.Name.EndsWith("GB", StringComparison.OrdinalIgnoreCase) ? "co.uk" : "com" };
            wv.CoreWebView2.Navigate("https://luna.amazon." + dom + "/claims/home");
            int tries = 0;
            var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            tick.Tick += async (_, _) =>
            {
                if (done) { tick.Stop(); return; }
                _ = KeepSessionAsync();
                try
                {
                    try { await wv.CoreWebView2.ExecuteScriptAsync(OpenTab); } catch { }
                    var raw = await wv.CoreWebView2.ExecuteScriptAsync(Scrape);
                    var json = System.Text.Json.JsonSerializer.Deserialize<string>(raw);
                    var arr = JsonNode.Parse(json ?? "[]") as JsonArray;
                    if (arr == null || arr.Count == 0)
                    {
                        if (++tries == 8)
                        {
                            main.LogAdd("Prime Gaming : aucun jeu trouvé sur " + wv.CoreWebView2.Source + " (titre : " + wv.CoreWebView2.DocumentTitle + ")");
                            try
                            {
                                // relevé de la page pour comprendre pourquoi aucune carte de jeu n'est reconnue
                                var dump = await wv.CoreWebView2.ExecuteScriptAsync("(()=>JSON.stringify({url:location.href,title:document.title,targets:[...new Set([...document.querySelectorAll('[data-a-target]')].map(e=>e.getAttribute('data-a-target')))].slice(0,80),links:[...document.querySelectorAll('a[href]')].slice(0,60).map(a=>a.getAttribute('href')),text:(document.body.innerText||'').slice(0,6000)}))()");
                                File.WriteAllText(Path.Combine(Paths.Data, "prime_page.txt"), System.Text.Json.JsonSerializer.Deserialize<string>(dump) ?? dump);
                                info.Text = "Aucun jeu reconnu sur cette page. Si tu es connecté à Amazon, envoie le fichier prime_page.txt (dossier %APPDATA%\\Sanctuary) pour que je règle la lecture.";
                            }
                            catch { }
                        }
                        return;
                    }
                    var list = arr.Select(x => new[] { x["t"]?.ToString(), x["i"]?.ToString(), x["u"]?.ToString() }).Where(x => !string.IsNullOrWhiteSpace(x[0])).ToList();
                    if (list.Count == 0) return;
                    done = true; tick.Stop();
                    main.SavePrimeGames(list.Select(x => (x[0], x[1], x[2])).ToList());
                    info.Text = $"✔ {list.Count} jeu(x) Prime Gaming récupéré(s). Fermeture…";
                    await Task.Delay(1500); Close();
                }
                catch { }
            };
            tick.Start();
            Closed += (_, _) => tick.Stop();
        }
        catch (Exception ex) { info.Text = "Impossible d'ouvrir la page : " + ex.Message; }
    }
}

public partial class MainWindow
{
    DateTime primeTried = DateTime.MinValue;
    string PrimeFile => Path.Combine(Paths.Data, "prime.json");

    internal void SavePrimeGames(List<(string Title, string Image, string Url)> games)
    {
        try
        {
            var arr = new JsonArray();
            foreach (var g in games) arr.Add(new JsonObject { ["t"] = System.Text.RegularExpressions.Regex.Replace(g.Title ?? "", @"\s*(récupérer le jeu|récupéré|comment jouer|claim game|claimed|how to play)\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim(), ["i"] = g.Image, ["u"] = g.Url, ["v"] = 2 });
            File.WriteAllText(PrimeFile, arr.ToJsonString());
            LogAdd($"Prime Gaming : {games.Count} jeu(x) lu(s) sur le compte Amazon.");
        }
        catch (Exception ex) { LogAdd("Prime Gaming : " + ex.Message); }
        _ = LoadFreeAsync();
    }

    List<FreeGame> PrimeFromAccount()
    {
        var res = new List<FreeGame>();
        try
        {
            if (!File.Exists(PrimeFile)) return res;
            foreach (var x in JsonNode.Parse(File.ReadAllText(PrimeFile)) as JsonArray ?? new JsonArray())
            {
                var t = x?["t"]?.ToString(); if (string.IsNullOrWhiteSpace(t)) continue;
                if ((int?)x?["v"] != 2) continue;          // ancien relevé (pouvait contenir des jeux « Jouer ») : ignoré jusqu'au prochain scan
                if (System.Text.RegularExpressions.Regex.IsMatch(t, @"\b(jouer|play)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)) continue;
                t = System.Text.RegularExpressions.Regex.Replace(t, @"\s*(récupérer le jeu|récupéré|comment jouer|claim game|claimed|how to play)\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim(); if (t.Length == 0) continue;
                res.Add(new FreeGame(CleanFreeTitle(t), "Prime Gaming", null, x["i"]?.ToString(), x["u"]?.ToString() ?? "https://gaming.amazon.com/home", null, "prime"));
            }
        }
        catch { }
        return res;
    }

    /// <summary>Met à jour les jeux Prime Gaming en arrière-plan (fenêtre hors écran) si le dernier relevé date de plus de 12 h.</summary>
    void PrimeAutoRefresh()
    {
        try
        {
            bool old = !File.Exists(PrimeFile) || (DateTime.Now - File.GetLastWriteTime(PrimeFile)).TotalHours > 12 || !File.ReadAllText(PrimeFile).Contains("\"v\":2");
            if (!old || (DateTime.Now - primeTried).TotalHours < 2) return;          // au plus un essai discret toutes les 2 h
            primeTried = DateTime.Now; new PrimeLoginWindow(this, true).Show();
        }
        catch { }
    }

    void PrimeLogin_Click(object sender, RoutedEventArgs e) => OpenPrimeLogin();
    void OpenPrimeLogin() { try { new PrimeLoginWindow(this).Show(); } catch (Exception ex) { LogAdd("Prime Gaming : " + ex.Message); } }
}
