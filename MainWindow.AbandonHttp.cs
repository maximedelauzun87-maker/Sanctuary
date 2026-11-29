using System.IO;
using System.Net.Http;
using System.Windows;

namespace RAWGame;

/// <summary>Téléchargement direct par Sanctuary (avec barre de progression) quand un lien pointe vers un fichier de jeu : aucun gestionnaire externe (FDM, navigateur) n'intervient.</summary>
public partial class MainWindow
{
    static readonly System.Text.RegularExpressions.Regex AbanFileRx = new(@"\.(zip|7z|rar|exe|iso|bin|cue|img)(\?.*)?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    readonly HashSet<string> abanBusy = new();

    /// <summary>Vrai si le lien est un fichier de jeu : le téléchargement démarre alors dans Sanctuary.</summary>
    bool AbanTryDownload(string uri)
    {
        try
        {
            if (!Uri.TryCreate(uri, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return false;
            if (!AbanFileRx.IsMatch(u.AbsolutePath)) return false;
            if (!abanBusy.Add(u.AbsoluteUri)) return true;
            _ = AbanHttpDownloadAsync(u);
            return true;
        }
        catch { return false; }
    }

    async Task AbanHttpDownloadAsync(Uri u)
    {
        string name = null;
        try
        {
            name = Uri.UnescapeDataString(Path.GetFileName(u.AbsolutePath));
            if (string.IsNullOrWhiteSpace(name)) name = "jeu.zip";
            var dir = AbanDownloads; Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, name);
            ShowAbanBar($"⬇  {name}", 0, true);
            SetStatus($"⬇ Téléchargement de « {name} » dans {dir}…");

            var cts = new CancellationTokenSource();
            TaskCompletionSource<bool> resume = null;
            abanPaused = false; abanPauseBtn.Content = "⏸  Pause";
            abanPause = () => { resume = new TaskCompletionSource<bool>(); };
            abanResume = () => { resume?.TrySetResult(true); };
            abanStop = () => { cts.Cancel(); resume?.TrySetResult(false); };

            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true, UseCookies = false }) { Timeout = Timeout.InfiniteTimeSpan };
            var wv = abanWeb?.CoreWebView2;
            string cookie = null;
            try { var cs = await wv.CookieManager.GetCookiesAsync(u.GetLeftPart(UriPartial.Authority)); if (cs.Count > 0) cookie = string.Join("; ", cs.Select(c => c.Name + "=" + c.Value)); } catch { }
            string referer = wv?.Source, ua = wv?.Settings.UserAgent ?? "Mozilla/5.0";
            long tot = 0, got = 0, lastUi = 0;
            try
            {
                while (true)          // chaque tour = une connexion ; une pause la coupe, la reprise redemande la suite du fichier (Range)
                {
                    var req = new HttpRequestMessage(HttpMethod.Get, u);
                    req.Headers.TryAddWithoutValidation("User-Agent", ua);
                    if (!string.IsNullOrEmpty(referer)) req.Headers.Referrer = new Uri(referer);
                    if (cookie != null) req.Headers.TryAddWithoutValidation("Cookie", cookie);
                    if (got > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(got, null);
                    using var resp = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                    resp.EnsureSuccessStatusCode();
                    if (resp.Content.Headers.ContentType?.MediaType == "text/html") throw new Exception("le site renvoie une page web (téléchargement refusé ou lien expiré)");
                    if (got > 0 && resp.StatusCode != System.Net.HttpStatusCode.PartialContent) got = 0;          // le serveur ne reprend pas : on repart du début
                    tot = got + (resp.Content.Headers.ContentLength ?? 0); if (resp.Content.Headers.ContentLength == null) tot = 0;
                    bool paused = false;
                    await using (var src = await resp.Content.ReadAsStreamAsync(cts.Token))
                    await using (var dst = new FileStream(path, got > 0 ? FileMode.Append : FileMode.Create))
                    {
                        var buf = new byte[81920]; int n;
                        while ((n = await src.ReadAsync(buf, 0, buf.Length, cts.Token)) > 0)
                        {
                            await dst.WriteAsync(buf, 0, n, cts.Token); got += n;
                            if (Environment.TickCount64 - lastUi > 150)
                            {
                                lastUi = Environment.TickCount64;
                                ShowAbanBar($"⬇  {name}  —  {got / 1048576.0:0.0}" + (tot > 0 ? $" / {tot / 1048576.0:0.0} Mo  ({got * 100.0 / tot:0} %)" : " Mo"), tot > 0 ? got * 100.0 / tot : 0, tot <= 0);
                            }
                            if (resume != null && !resume.Task.IsCompleted) { paused = true; break; }
                        }
                    }
                    if (!paused) break;
                    ShowAbanBar($"⏸  {name}  —  en pause ({got / 1048576.0:0.0}" + (tot > 0 ? $" / {tot / 1048576.0:0.0}" : "") + " Mo)", tot > 0 ? got * 100.0 / tot : 0, false);
                    if (!await resume.Task) throw new OperationCanceledException();
                    resume = null;
                }
            }
            catch (OperationCanceledException)
            {
                try { File.Delete(path); } catch { }
                ShowAbanBar($"⏹  Téléchargement arrêté : {name}", 0, false);
                SetStatus($"⏹ Téléchargement arrêté : {name}");
                return;
            }
            ShowAbanBar($"✔  {name} téléchargé — installation dans la bibliothèque…", 100, false);
            await AbanFinishAsync(path);
            await Task.Delay(3000); abanBarBox.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            LogAdd("Abandonware : téléchargement " + ex.Message);
            ShowAbanBar($"✖  Téléchargement impossible : {ex.Message}", 0, false);
            SetStatus("✖ Téléchargement impossible : " + ex.Message);
        }
        finally { abanBusy.Remove(u.AbsoluteUri); }
    }
}
