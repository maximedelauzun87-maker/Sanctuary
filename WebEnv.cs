using System.IO;
using Microsoft.Web.WebView2.Core;

namespace RAWGame;

/// <summary>Un seul environnement WebView2 pour tout Sanctuary (même dossier, mêmes options) : WebView2 refuse deux environnements différents sur le même dossier. Lecture automatique autorisée pour que les vidéos démarrent seules.</summary>
static class WebEnv
{
    static Task<CoreWebView2Environment> env;

    public static Task<CoreWebView2Environment> GetAsync()
    {
        lock (typeof(WebEnv))
        {
            if (env == null || env.IsFaulted)
            {
                var folder = Path.Combine(Paths.Data, "webview");
                Directory.CreateDirectory(folder);
                env = CoreWebView2Environment.CreateAsync(null, folder, new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required"));
            }
            return env;
        }
    }
}
