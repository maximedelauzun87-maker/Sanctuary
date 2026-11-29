using System.IO;
using Microsoft.Web.WebView2.Core;

namespace RAWGame;

/// <summary>Lecteur YouTube sans « erreur 153 » : YouTube refuse les intégrations sans origine web valide. On sert une petite page locale en https (rawgame.local) qui contient le lecteur : YouTube reçoit alors un référent correct.</summary>
static class YoutubePlayer
{
    const string Html = @"<!doctype html><html><head><meta charset=""utf-8""><meta name=""referrer"" content=""strict-origin-when-cross-origin"">
<style>html,body{margin:0;height:100%;background:#000;overflow:hidden}iframe{border:0;width:100%;height:100%}</style></head><body><script>
var q=new URLSearchParams(location.search),v=q.get('v');
var u='https://www.youtube.com/embed/'+v+'?autoplay=1&rel=0&modestbranding=1&playsinline=1&origin='+encodeURIComponent(location.origin)
 +'&controls='+(q.get('controls')||'1')+(q.get('mute')=='1'?'&mute=1':'')+(q.get('loop')=='1'?'&loop=1&playlist='+v:'');
var f=document.createElement('iframe');f.src=u;f.allow='autoplay; encrypted-media; picture-in-picture; fullscreen';
f.referrerPolicy='strict-origin-when-cross-origin';f.allowFullscreen=true;document.body.appendChild(f);
</script></body></html>";

    public static void Play(CoreWebView2 core, string id, bool mute = false, bool controls = true, bool loop = false)
    {
        var dir = Path.Combine(Paths.Data, "webview", "player");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "player.html");
        try { if (!File.Exists(file) || File.ReadAllText(file) != Html) File.WriteAllText(file, Html); } catch { }
        try { core.SetVirtualHostNameToFolderMapping("rawgame.local", dir, CoreWebView2HostResourceAccessKind.Allow); } catch { }
        core.Navigate($"https://rawgame.local/player.html?v={id}&mute={(mute ? 1 : 0)}&controls={(controls ? 1 : 0)}&loop={(loop ? 1 : 0)}");
    }
}
