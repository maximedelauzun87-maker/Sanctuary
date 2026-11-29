using System.Text.Json;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace RAWGame;

/// <summary>Navigateur intégré invisible (hors écran) : ouvre une page comme un vrai navigateur (les moteurs de recherche et les sites de guides refusent les requêtes directes) puis lit un résultat avec un petit script.</summary>
public class GuideBrowser : Window
{
    static readonly SemaphoreSlim gate = new(1, 1);
    readonly WebView2 wv = new();
    readonly TaskCompletionSource<string> tcs = new();
    readonly string url, js; readonly int seconds;

    GuideBrowser(string url, string js, int seconds)
    {
        this.url = url; this.js = js; this.seconds = seconds;
        Width = 1100; Height = 800; WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -12000; Top = -12000; ShowInTaskbar = false; ShowActivated = false; WindowStyle = WindowStyle.None;
        Content = wv;
        Loaded += async (_, _) => await RunAsync();
        Closed += (_, _) => tcs.TrySetException(new Exception("fenêtre fermée"));
    }

    /// <summary>Charge l'adresse puis renvoie le texte rendu par le script js (une chaîne). Une seule page à la fois.</summary>
    public static async Task<string> GetAsync(string url, string js, int seconds = 25)
    {
        await gate.WaitAsync();
        try
        {
            GuideBrowser w = null;
            await Application.Current.Dispatcher.InvokeAsync(() => { w = new GuideBrowser(url, js, seconds); w.Show(); });
            try { return await w.tcs.Task; }
            finally { await Application.Current.Dispatcher.InvokeAsync(() => w.Close()); }
        }
        finally { gate.Release(); }
    }

    async Task RunAsync()
    {
        try
        {
            var env = await WebEnv.GetAsync();
            await wv.EnsureCoreWebView2Async(env);
            var nav = new TaskCompletionSource<bool>();
            wv.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document);
            wv.CoreWebView2.WebResourceRequested += (_, e) => e.Request.Headers.SetHeader("Accept-Language", "fr-FR,fr;q=0.9");          // pages en français quand elles existent
            wv.CoreWebView2.NavigationCompleted += (_, _) => nav.TrySetResult(true);
            wv.CoreWebView2.Navigate(url);
            await Task.WhenAny(nav.Task, Task.Delay(seconds * 1000));
            string res = "";
            var end = DateTime.UtcNow.AddSeconds(Math.Max(4, seconds / 2));
            for (int i = 0; i < 8 && IsLoaded; i++)          // laisse le temps au script de la page de remplir les résultats
            {
                await Task.Delay(i == 0 ? 1200 : 1000);
                var raw = await wv.CoreWebView2.ExecuteScriptAsync(js);
                res = JsonSerializer.Deserialize<string>(raw) ?? "";
                if (res.Length > 40 && res != "[]") break;
                if (DateTime.UtcNow > end) break;
            }
            tcs.TrySetResult(res);
        }
        catch (WebView2RuntimeNotFoundException) { tcs.TrySetException(new Exception("WebView2 absent de Windows")); }
        catch (Exception ex) { tcs.TrySetException(ex); }
    }
}
