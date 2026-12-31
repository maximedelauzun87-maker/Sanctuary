using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>
/// Petit navigateur intégré (WebView2) : Exophase refuse les requêtes directes (HTTP 403, protection anti-robot).
/// On ouvre la page comme un vrai navigateur, on attend son chargement puis on lit le texte affiché.
/// Si Exophase demande de cocher « Je suis humain », il suffit de le faire dans la fenêtre.
/// </summary>
public class ExophaseWindow : Window
{
    readonly WebView2 wv = new();
    readonly TaskCompletionSource<string> tcs = new();
    readonly string url;

    ExophaseWindow(string url)
    {
        this.url = url;
        Title = "Exophase — lecture du profil";
        Width = 900; Height = 650;
        if (Silent)
        {
            // lecture automatique : fenêtre hors écran, sans barre des tâches, sans voler le focus
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = -12000; Top = -12000;
            ShowInTaskbar = false; ShowActivated = false; WindowStyle = WindowStyle.None;
        }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = wv;
        Loaded += async (_, _) => await RunAsync();
        Closed += (_, _) => tcs.TrySetException(new Exception("fenêtre fermée avant la fin de la lecture"));
    }

    public static bool Silent;
    string mode = "text";
    Action<string> log;
    public static async Task<string> GetGamesJsonAsync(string url, Window owner, Action<string> log)
    {
        var w = new ExophaseWindow(url) { mode = "games", log = log };
        if (!Silent && owner != null && owner.IsVisible) w.Owner = owner;
        w.Show();
        try { return await w.tcs.Task; }
        finally { w.Close(); }
    }

    string fetchUrl;

    /// <summary>Profil Exophase Retro : charge la page, la fait défiler jusqu'au bout et renvoie tout son texte.</summary>
    public static async Task<string> GetRetroTextAsync(string url, Window owner, Action<string> log)
    {
        var w = new ExophaseWindow(url) { mode = "retro", log = log };
        if (!Silent && owner != null && owner.IsVisible) w.Owner = owner;
        w.Show();
        try { return await w.tcs.Task; }
        finally { w.Close(); }
    }

    async Task<string> RetroPageAsync()
    {
        await Task.Delay(6000);          // la liste des jeux est chargée après la page
        string last = ""; int stable = 0;
        for (int i = 0; i < 60 && IsLoaded; i++)
        {
            await wv.CoreWebView2.ExecuteScriptAsync("window.scrollTo(0,document.body.scrollHeight)");
            await Task.Delay(1200);
            var raw = await wv.CoreWebView2.ExecuteScriptAsync("document.body ? document.body.innerText : ''");
            var t = JsonSerializer.Deserialize<string>(raw) ?? "";
            if (t.Length == last.Length) { if (++stable >= 3) break; } else stable = 0;
            last = t;
        }
        return last;
    }

    /// <summary>Ouvre la page des succès d'un jeu sur Exophase et renvoie les lignes lues (JSON) une fois la page remplie.</summary>
    public static async Task<string> GetAchPageAsync(string url, Window owner, Action<string> log, int seconds)
    {
        var w = new ExophaseWindow(url) { mode = "ach", log = log, seconds = seconds };
        if (!Silent && owner != null && owner.IsVisible) w.Owner = owner;
        w.Show();
        try { return await w.tcs.Task; }
        finally { w.Close(); }
    }
    int seconds = 120;

    async Task<string> AchPageAsync()
    {
        const string js = @"(()=>{const links=[...document.querySelectorAll('a[href*=""/achievement/""]')];const seen=new Set();const rows=[];
for(const a of links){let p=a;for(let i=0;i<7&&p.parentElement;i++){p=p.parentElement;if(/%/.test(p.innerText)&&p.querySelectorAll('a[href*=""/achievement/""]').length===1)break;}
if(seen.has(p))continue;seen.add(p);
rows.push({url:a.href,title:a.innerText.trim(),text:p.innerText,cls:(p.className||'')+' '+(p.parentElement?p.parentElement.className:''),img:(p.querySelector('img')||{}).src||''});}
return JSON.stringify(rows);})()";
        await Task.Delay(3000);                  // laisse le script de la page ajouter les dates de déblocage
        var raw = await wv.CoreWebView2.ExecuteScriptAsync(js);
        return JsonSerializer.Deserialize<string>(raw) ?? "[]";
    }
    /// <summary>Ouvre le profil (pour passer la protection du site), puis lit une adresse de l'API depuis la page elle-même.</summary>
    public static async Task<string> FetchUrlAsync(string profileUrl, string fetchUrl, Window owner, Action<string> log)
    {
        var w = new ExophaseWindow(profileUrl) { mode = "one", log = log, fetchUrl = fetchUrl };
        if (!Silent && owner != null && owner.IsVisible) w.Owner = owner;
        w.Show();
        try { return await w.tcs.Task; }
        finally { w.Close(); }
    }

    public static async Task<string> GetTextAsync(string url, Window owner)
    {
        var w = new ExophaseWindow(url);
        if (!Silent && owner != null && owner.IsVisible) w.Owner = owner;
        w.Show();
        try { return await w.tcs.Task; }
        finally { w.Close(); }
    }

    /// <summary>Retrouve l'identifiant du joueur dans la page puis lit sa liste de jeux (api.exophase.com) depuis la page elle-même.</summary>
    async Task<string> FetchOneAsync()
    {
        var u = JsonSerializer.Serialize(fetchUrl);
        await wv.CoreWebView2.ExecuteScriptAsync("window.__one=null;(async()=>{try{const r=await fetch(" + u
            + ",{credentials:'include'});window.__one=r.ok?await r.text():JSON.stringify({err:'HTTP '+r.status});}catch(e){window.__one=JSON.stringify({err:String(e)});}})()");
        for (int i = 0; i < 40 && IsLoaded; i++)
        {
            await Task.Delay(500);
            var r = await wv.CoreWebView2.ExecuteScriptAsync("window.__one");
            if (r != "null") return JsonSerializer.Deserialize<string>(r) ?? "";
        }
        throw new Exception("délai dépassé");
    }

    async Task<string> FetchGamesAsync()
    {
        var raw = await wv.CoreWebView2.ExecuteScriptAsync("document.documentElement.outerHTML");
        var html = JsonSerializer.Deserialize<string>(raw) ?? "";
        string id = null;
        foreach (var pat in new[] { @"public/player/(\d+)", @"""player_?id""\s*:\s*""?(\d+)", @"data-player-?id=""(\d+)""", @"player_?id=(\d+)", @"/api/player/(\d+)" })
        {
            var m = System.Text.RegularExpressions.Regex.Match(html, pat, System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (m.Success) { id = m.Groups[1].Value; break; }
        }
        if (id == null)
        {
            var i = html.IndexOf("player", StringComparison.OrdinalIgnoreCase);
            log?.Invoke("Exophase : identifiant du joueur introuvable. HTML autour de « player » : " + (i >= 0 ? html.Substring(Math.Max(0, i - 200), Math.Min(600, html.Length - Math.Max(0, i - 200))) : "(aucun)"));
            throw new Exception("identifiant du joueur introuvable dans la page (voir le journal)");
        }
        log?.Invoke("Exophase : identifiant joueur " + id);

        var js = "window.__exo=null;(async()=>{try{let all=[];const F=async(u)=>{try{return await fetch(u);}catch(e1){return await fetch(u,{credentials:'include'});}};for(let p=1;p<=80;p++){const r=await F('https://api.exophase.com/public/player/" + id
            + "/games?page='+p);if(!r.ok){if(p==1){window.__exo=JSON.stringify({err:'HTTP '+r.status});return;}break;}"
            + "const j=await r.json();const g=j.games||j.list||j.data||[];if(!g.length)break;all.push(...g);if(j.page&&j.pages&&p>=j.pages)break;}"
            + "window.__exo=JSON.stringify({games:all});}catch(e){window.__exo=JSON.stringify({err:String(e)});}})()";
        await wv.CoreWebView2.ExecuteScriptAsync(js);
        for (int i = 0; i < 120 && IsLoaded; i++)
        {
            await Task.Delay(1000);
            var r = await wv.CoreWebView2.ExecuteScriptAsync("window.__exo");
            if (r != "null")
            {
                var s = JsonSerializer.Deserialize<string>(r) ?? "";
                if (s.Contains("\"err\"")) throw new Exception("API Exophase : " + s);
                return s;
            }
        }
        throw new Exception("délai dépassé pendant la lecture de la liste des jeux");
    }

    async Task RunAsync()
    {
        try
        {
            var folder = Path.Combine(Paths.Data, "webview");
            Directory.CreateDirectory(folder);
            var env = await WebEnv.GetAsync();
            await wv.EnsureCoreWebView2Async(env);
            wv.CoreWebView2.Navigate(url);

            var end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end && IsLoaded)
            {
                await Task.Delay(1500);
                var raw = await wv.CoreWebView2.ExecuteScriptAsync("document.body ? document.body.innerText : ''");
                var text = JsonSerializer.Deserialize<string>(raw) ?? "";
                if (mode == "ach" && text.Contains("Just a moment", StringComparison.OrdinalIgnoreCase) == false
                    && await wv.CoreWebView2.ExecuteScriptAsync("document.querySelectorAll('a[href*=\\\"/achievement/\\\"]').length") is var cnt && cnt != "0" && cnt != "null")
                { tcs.TrySetResult(await AchPageAsync()); return; }
                if (mode == "retro")
                {
                    if (!text.Contains("Just a moment", StringComparison.OrdinalIgnoreCase) && !text.Contains("Verify you are human", StringComparison.OrdinalIgnoreCase)
                        && System.Text.RegularExpressions.Regex.IsMatch(text, @"\b\d+\s?[hm]\b"))
                    { tcs.TrySetResult(await RetroPageAsync()); return; }
                    continue;
                }
                if (mode == "ach") continue;
                if (text.Length > 300 && text.Contains("achievements", StringComparison.OrdinalIgnoreCase)
                    && !text.Contains("Just a moment", StringComparison.OrdinalIgnoreCase)
                    && !text.Contains("Verify you are human", StringComparison.OrdinalIgnoreCase))
                {
                    if (mode == "text") { tcs.TrySetResult(text); return; }
                    if (mode == "one") { tcs.TrySetResult(await FetchOneAsync()); return; }
                    tcs.TrySetResult(await FetchGamesAsync());
                    return;
                }
            }
            tcs.TrySetException(new Exception("délai dépassé (page Exophase non chargée)"));
        }
        catch (WebView2RuntimeNotFoundException)
        {
            tcs.TrySetException(new Exception("WebView2 est absent de Windows : installez « Microsoft Edge WebView2 Runtime »"));
        }
        catch (Exception ex) { tcs.TrySetException(ex); }
    }
}
