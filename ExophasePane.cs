using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>La page des succès Exophase du jeu, nettoyée (sans menu ni bandeau), intégrée directement dans la fiche du jeu.</summary>
public class ExophasePane : Grid
{
    readonly WebView2 wv = new();
    readonly TextBlock wait = new() { Text = "Chargement des succès depuis Exophase…", HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 14, Foreground = new SolidColorBrush(Color.FromRgb(0x8f, 0x98, 0xa0)) };
    // ne garde que la liste des succès : tout ce qui n'est pas sur le chemin vers elle est masqué (bandeau du jeu, statistiques, pubs, commentaires…)
    const string Only = @"(()=>{
const links=[...document.querySelectorAll('a[href*=""/achievement/""]')]; if(links.length<2||!document.body) return;
let anc=links[0]; while(anc&&!links.every(l=>anc.contains(l))) anc=anc.parentElement; if(!anc||anc===document.body) return;
let n=anc; while(n&&n.parentElement&&n!==document.body){ for(const s of n.parentElement.children){ if(s!==n&&s.tagName!=='SCRIPT'&&s.tagName!=='STYLE'&&s.id!=='rg-clean') s.style.setProperty('display','none','important'); } n=n.parentElement; }
document.body.style.setProperty('padding','0','important'); document.body.style.setProperty('margin','0','important');
document.documentElement.style.setProperty('background','#151922','important'); document.body.style.setProperty('background','#151922','important');
// succès en carrés qui se suivent : seule l'icône reste visible ; nom, description, rareté et date s'affichent au survol
let row=links[0]; while(row.parentElement&&!links.every(l=>row.parentElement.contains(l))) row=row.parentElement;
const box=row.parentElement;
if(box){
  const S=(e,k,v)=>e.style.setProperty(k,v,'important');
  S(box,'display','flex'); S(box,'flex-wrap','wrap'); S(box,'gap','6px'); S(box,'width','100%'); S(box,'align-content','flex-start'); S(box,'padding','8px');
  [...box.children].forEach(c=>{
    if(!c.querySelector('img')) { S(c,'display','none'); return; }
    S(c,'width','50px'); S(c,'height','50px'); S(c,'min-width','50px'); S(c,'margin','0'); S(c,'padding','0'); S(c,'overflow','hidden'); S(c,'border-radius','4px'); S(c,'float','none'); S(c,'position','relative'); S(c,'cursor','help'); S(c,'flex','none');
    const lines=(c.dataset.rgT||'').split('|').filter(Boolean);
    c.querySelectorAll('*').forEach(e=>{
      if(e.tagName==='IMG'){ S(e,'width','100%'); S(e,'height','100%'); S(e,'object-fit','cover'); S(e,'display','block'); S(e,'margin','0'); return; }
      if(e.querySelector('img')){ ['width','height'].forEach(k=>S(e,k,'100%')); S(e,'margin','0'); S(e,'padding','0'); S(e,'display','block'); S(e,'position','static'); return; }
      if(e.children.length===0){ const t=(e.textContent||'').trim(); if(t&&!lines.includes(t)) lines.push(t); }
      S(e,'display','none');
    });
    c.dataset.rgT=lines.join('|'); c.title=lines.join('\n');
    // état : classes CSS, sinon présence d'une date de déblocage dans le texte de la carte
    const cl=(c.className+' '+[...c.querySelectorAll('*')].map(e=>(typeof e.className==='string'?e.className:'')).join(' ')).toLowerCase();
    const all=(c.dataset.rgT||'');
    let st='?';
    if(/unearned|not-earned|notearned|locked|unachieved|incomplete/.test(cl)) st='0';
    else if(/(^|[\s_-])earned|unlocked|achieved/.test(cl)) st='1';
    else if(/\d{1,2}[\/.\-]\d{1,2}[\/.\-]\d{2,4}|\d{1,2}\s+(janv|févr|fevr|mars|avr|mai|juin|juil|août|aout|sept|oct|nov|déc|dec)|(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)[a-z]*\.?\s+\d{1,2},?\s+\d{4}|il y a|\bago\b|hier|yesterday/i.test(all)) st='1';
    c.dataset.rgS=st;
  });
  const cards=[...box.children].filter(c=>c.dataset.rgS);
  if(cards.some(c=>c.dataset.rgS==='1')) cards.forEach(c=>{ if(c.dataset.rgS==='?') c.dataset.rgS='0'; });
  window.rgApply=()=>{ const m=window.rgMode||'all'; let y=0,n=0; cards.forEach(c=>{ const s=c.dataset.rgS; if(s==='1')y++; else if(s==='0')n++;
      const show=m==='all'||s==='?'||(m==='yes'&&s==='1')||(m==='no'&&s==='0'); S(c,'display',show?'block':'none');
      const im=c.querySelector('img'); if(im){ S(im,'filter','none'); } });
    return y+','+n+','+cards.length; };
  window.rgApply();
}
})()";
    const string Run = ExophaseViewWindow.Clean + ";" + Only;
    List<string> urls = new();
    string gameName = "";
    int idx;
    bool started;

    readonly Border[] chips = new Border[3];
    readonly string[] modes = { "all", "yes", "no" };
    string mode = "all";

    void StyleChips()
    {
        for (int i = 0; i < 3; i++)
        {
            bool on = modes[i] == mode;
            chips[i].Background = new SolidColorBrush(on ? Color.FromRgb(0x7c, 0x5c, 0xff) : Color.FromRgb(0x2a, 0x2f, 0x3c));
            ((TextBlock)chips[i].Child).Foreground = on ? Brushes.White : new SolidColorBrush(Color.FromRgb(0xc6, 0xcc, 0xd8));
        }
    }

    /// <summary>Vrai si la page Exophase a bien été réduite à la liste des succès ; sinon on ne montre pas la page web brute (bleu-gris, avec menus et pubs).</summary>
    async Task<bool> CleanOkAsync()
    {
        try { return (await wv.CoreWebView2.ExecuteScriptAsync("typeof window.rgApply")).Contains("function"); } catch { return false; }
    }

    void ShowResult(bool ok)
    {
        if (ok) { wv.Visibility = Visibility.Visible; wait.Visibility = Visibility.Collapsed; }
        else { wv.Visibility = Visibility.Hidden; wait.Visibility = Visibility.Visible; wait.TextAlignment = TextAlignment.Center; wait.TextWrapping = TextWrapping.Wrap; wait.Text = "La liste des succès n'a pas pu être lue sur Exophase.\nUtilise « Voir sur Exophase » pour ouvrir la page du jeu."; }
    }

    async Task UpdateCountsAsync()
    {
        try
        {
            var r = await wv.CoreWebView2.ExecuteScriptAsync("window.rgApply?window.rgApply():''");
            var parts = (System.Text.Json.JsonSerializer.Deserialize<string>(r) ?? "").Split(',');
            if (parts.Length == 3)
            {
                ((TextBlock)chips[0].Child).Text = $"Tous ({parts[2]})";
                ((TextBlock)chips[1].Child).Text = $"✔ Débloqués ({parts[0]})";
                ((TextBlock)chips[2].Child).Text = $"🔒 À débloquer ({parts[1]})";
            }
        }
        catch { }
    }

    public ExophasePane()
    {
        Background = new SolidColorBrush(Color.FromRgb(0x15, 0x19, 0x22));
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        var bar = new WrapPanel { Margin = new Thickness(10, 8, 10, 4) };
        var labels = new[] { "Tous", "✔ Débloqués", "🔒 À débloquer" };
        for (int i = 0; i < 3; i++)
        {
            int k = i;
            chips[i] = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(11, 4, 11, 4), Margin = new Thickness(0, 0, 6, 0), Cursor = System.Windows.Input.Cursors.Hand,
                Child = new TextBlock { Text = labels[i], FontSize = 12 } };
            chips[i].MouseLeftButtonUp += async (_, _) =>
            {
                mode = modes[k]; StyleChips();
                try { await wv.CoreWebView2.ExecuteScriptAsync($"window.rgMode='{mode}';window.rgApply&&window.rgApply()"); } catch { }
            };
            bar.Children.Add(chips[i]);
        }
        StyleChips();
        SetRow(bar, 0); Children.Add(bar);
        SetRow(wait, 1); SetRow(wv, 1);
        wv.Visibility = Visibility.Hidden;
        Children.Add(wait); Children.Add(wv);
        Unloaded += (_, _) => { try { wv.Dispose(); } catch { } };
    }

    public async void Load(AchGame g, List<string> urls)
    {
        if (started) return;
        started = true; this.urls = urls; gameName = g.Name;
        try
        {
            var folder = Path.Combine(Paths.Data, "webview");
            Directory.CreateDirectory(folder);
            var env = await WebEnv.GetAsync();
            await wv.EnsureCoreWebView2Async(env);
            wv.CoreWebView2.WebResourceRequested += (_, e) => e.Request.Headers.SetHeader("Accept-Language", "fr-FR,fr;q=0.9");
            wv.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            wv.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; wv.CoreWebView2.Navigate(e.Uri); };
            wv.CoreWebView2.NavigationCompleted += async (_, _) =>
            {
                var t = await wv.CoreWebView2.ExecuteScriptAsync("document.title");
                if ((t.Contains("404") || t.Contains("Not Found", StringComparison.OrdinalIgnoreCase)) && idx + 1 < urls.Count) { wv.CoreWebView2.Navigate(urls[++idx]); return; }
                for (int i = 0; i < 6 && IsLoaded; i++) { await Task.Delay(i == 0 ? 500 : 1500); try { await wv.CoreWebView2.ExecuteScriptAsync(Run + ";window.rgMode='" + mode + "';window.rgApply&&window.rgApply()"); } catch { } await UpdateCountsAsync(); if (await CleanOkAsync()) { ShowResult(true); break; } }
                if (IsLoaded && !await CleanOkAsync()) ShowResult(false);
            };
            await wv.CoreWebView2.AddScriptToExecuteOnDocumentCreatedAsync(
                "(()=>{const t0=Date.now();const iv=setInterval(()=>{try{" + ExophaseViewWindow.Clean + "}catch(e){} if(Date.now()-t0>15000)clearInterval(iv);},80);" +
                "const s=document.createElement('style');s.textContent='header,nav,footer,.navbar,[class*=navbar],[class*=topbar],[id*=header],[id*=navbar]{display:none!important}';(document.head||document.documentElement).appendChild(s);})()");
            wv.CoreWebView2.DOMContentLoaded += async (_, _) =>
            {
                try { await wv.CoreWebView2.ExecuteScriptAsync(Run); } catch { }
                await Task.Delay(3000);
                await UpdateCountsAsync();
                if (await CleanOkAsync()) ShowResult(true);          // sinon on attend les nouvelles tentatives, sans montrer la page brute
            };
            wv.CoreWebView2.Navigate(urls[0]);
        }
        catch (Exception ex) { wait.Text = "Affichage impossible : " + ex.Message; }
    }
}
