using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace StoveGames;

/// <summary>Jeu lu via l'API STOVE (même méthode que le plugin Playnite : jeton SUAT de la session + liste « own-games »).</summary>
public sealed class ApiGame
{
    public string Name { get; set; } = "";
    public string GameId { get; set; } = "";      // sert à lancer / installer : sgup://run/{GameId}
    public long ProductNo { get; set; }
    public long PlaySeconds { get; set; }
}

public sealed class StoveSession
{
    public string Access { get; set; } = "";
    public string Refresh { get; set; } = "";
    public string Member { get; set; } = "";
}

public static class StoveApi
{
    public static StoveSession? LoadSession(string file)
    {
        try { return System.IO.File.Exists(file) ? JsonSerializer.Deserialize<StoveSession>(System.IO.File.ReadAllText(file)) : null; } catch { return null; }
    }
    static void SaveSession(string file, StoveSession s) { try { System.IO.File.WriteAllText(file, JsonSerializer.Serialize(s)); } catch { } }

    /// <summary>Renouvelle le jeton avec le jeton de rafraîchissement (comme le plugin Playnite) : plus besoin de se reconnecter.</summary>
    public static async Task<StoveSession?> RenewAsync(StoveSession s, string file, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(s.Refresh)) return null;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.Add("Authorization", "Bearer " + s.Access);
            http.DefaultRequestHeaders.Add("caller-id", "indie-web-store");
            http.DefaultRequestHeaders.Add("X-Lang", "en"); http.DefaultRequestHeaders.Add("X-Nation", "US"); http.DefaultRequestHeaders.Add("X-Device-Type", "pc");
            http.DefaultRequestHeaders.Add("X-Timezone", "America/Los_Angeles"); http.DefaultRequestHeaders.Add("X-Utc-Offset", "-420");
            http.DefaultRequestHeaders.Add("Origin", "https://store.onstove.com"); http.DefaultRequestHeaders.Add("Referer", "https://store.onstove.com/");
            http.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0.7499.194 Safari/537.36");
            http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            var body = "refresh_token=" + Uri.EscapeDataString(s.Refresh) + "&properties=[\"user_id\",\"country_cd\",\"person_verify_yn\",\"parent_verify_yn\"]";
            var content = new ByteArrayContent(System.Text.Encoding.UTF8.GetBytes(body));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/x-www-form-urlencoded");
            var resp = await http.PostAsync("https://auth.onstove.com/v1.0/common/renew", content, ct);
            if (!resp.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("value", out var v) || v.ValueKind != JsonValueKind.Object) return null;
            var acc = v.TryGetProperty("access_token", out var a) ? a.GetString() : null;
            if (string.IsNullOrEmpty(acc)) return null;
            var rt = v.TryGetProperty("refresh_token", out var r) ? r.GetString() : null;
            var mem = s.Member;
            if (v.TryGetProperty("member", out var m) && m.TryGetProperty("member_no", out var mn)) mem = mn.ValueKind == JsonValueKind.Number ? mn.GetInt64().ToString() : (mn.GetString() ?? mem);
            var ns = new StoveSession { Access = acc!, Refresh = string.IsNullOrEmpty(rt) ? s.Refresh : rt!, Member = mem };
            SaveSession(file, ns);
            return ns;
        }
        catch { return null; }
    }

    /// <summary>Lit les jeux possédés. Renvoie null si la session n'a pas de jeton valide (on retombe alors sur la lecture de la page).</summary>
    public static async Task<List<ApiGame>?> FetchOwnedAsync(CoreWebView2 core, string memberNo, string sessionFile, CancellationToken ct = default)
    {
        string? token = null, refresh = null;
        foreach (var url in new[] { "https://store.onstove.com/", "https://accounts.onstove.com/", "https://profile.onstove.com/", "https://api.onstove.com/" })
        {
            try
            {
                var cookies = await core.CookieManager.GetCookiesAsync(url);
                token ??= cookies.FirstOrDefault(c => c.Name == "SUAT")?.Value;
                refresh ??= cookies.FirstOrDefault(c => c.Name == "RFT")?.Value ?? cookies.FirstOrDefault(c => c.Name == "SURT")?.Value;
            }
            catch { }
        }
        if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(memberNo)) return null;
        // on garde la session pour ne plus avoir à se reconnecter (renouvelée automatiquement ensuite)
        if (!string.IsNullOrEmpty(refresh)) SaveSession(sessionFile, new StoveSession { Access = token!, Refresh = refresh!, Member = memberNo });
        return await FetchWithTokenAsync(token!, memberNo, ct);
    }

    public static async Task<List<ApiGame>?> FetchWithTokenAsync(string token, string memberNo, CancellationToken ct = default)
    {

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.Add("Authorization", "Bearer " + token);
        http.DefaultRequestHeaders.Add("X-Lang", "en");
        http.DefaultRequestHeaders.Add("X-Nation", "US");
        http.DefaultRequestHeaders.Add("X-Device-Type", "P01");
        http.DefaultRequestHeaders.Add("X-Timezone", "America/Los_Angeles");
        http.DefaultRequestHeaders.Add("X-Utc-Offset", "-420");
        http.DefaultRequestHeaders.Add("Origin", "https://store.onstove.com");
        http.DefaultRequestHeaders.Add("Referer", "https://store.onstove.com/");
        http.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.6998.205 Safari/537.36");
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        var all = new List<ApiGame>();
        int page = 1, pages = 1;
        do
        {
            ct.ThrowIfCancellationRequested();
            var url = $"https://api.onstove.com/myindie/v1.1/own-games?member_no={memberNo}&product_type=GAME&size=30&page={page}&timestemp={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}";
            var resp = await http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return all.Count > 0 ? all : null;
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
            if (!doc.RootElement.TryGetProperty("value", out var v) || !v.TryGetProperty("content", out var content)) break;
            if (v.TryGetProperty("total_pages", out var tp) && tp.TryGetInt32(out var t)) pages = t;
            foreach (var it in content.EnumerateArray())
            {
                if (it.TryGetProperty("has_ownership", out var ho) && ho.ValueKind == JsonValueKind.False) continue;
                string S(string n) => it.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? "" : "";
                long L(string n) => it.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetInt64(out var x) ? x : 0;
                var name = S("product_name"); if (string.IsNullOrWhiteSpace(name)) continue;
                all.Add(new ApiGame { Name = name.Trim(), GameId = S("game_id"), ProductNo = L("product_no"), PlaySeconds = L("play_time") });
            }
            page++;
        } while (page <= pages && page < 40);
        return all;
    }
}
