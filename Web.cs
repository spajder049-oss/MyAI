using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Поиск в интернете и чтение страниц (без ключей и регистрации).
// Пробует DuckDuckGo, затем Bing, затем Википедию. Если один заблокирован (403), берёт следующий.
static class Web
{
    const string BrowserUA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/130.0.0.0 Safari/537.36";
    static readonly HttpClient Http = Make(BrowserUA);
    static readonly HttpClient Wp = Make("MyAI/1.0 (personal local assistant)");

    static HttpClient Make(string ua)
    {
        var h = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd(ua);
        h.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ru,en;q=0.8");
        return h;
    }

    public static async Task<List<string>> Search(string q, int n = 3)
    {
        var engines = new Func<string, int, Task<List<string>>>[] { Ddg, Bing, Wiki };
        foreach (var engine in engines)
        {
            try { var r = await engine(q, n); if (r.Count > 0) return r; }
            catch { }
        }
        return new List<string>();
    }

    static async Task<List<string>> Ddg(string q, int n)
    {
        var resp = await Http.PostAsync("https://html.duckduckgo.com/html/",
            new FormUrlEncodedContent(new Dictionary<string, string> { { "q", q } }));
        resp.EnsureSuccessStatusCode();
        var html = await resp.Content.ReadAsStringAsync();
        var urls = new List<string>();
        foreach (Match m in Regex.Matches(html, "<a[^>]*result__a[^>]*>"))
        {
            var h = WebUtility.HtmlDecode(Regex.Match(m.Value, "href=\"([^\"]+)\"").Groups[1].Value);
            var u = Regex.Match(h, "uddg=([^&]+)");
            if (u.Success) h = Uri.UnescapeDataString(u.Groups[1].Value);
            if (h.StartsWith("//")) h = "https:" + h;
            if (h.StartsWith("http") && !urls.Contains(h)) urls.Add(h);
            if (urls.Count >= n) break;
        }
        return urls;
    }

    static string Pad(string s) => s + new string('=', (4 - s.Length % 4) % 4);

    static async Task<List<string>> Bing(string q, int n)
    {
        var html = await Http.GetStringAsync("https://www.bing.com/search?setlang=ru&q=" + Uri.EscapeDataString(q));
        var urls = new List<string>();
        foreach (Match m in Regex.Matches(html, "<li class=\"b_algo\"[\\s\\S]*?<h2[^>]*>\\s*<a[^>]*href=\"([^\"]+)\""))
        {
            var h = WebUtility.HtmlDecode(m.Groups[1].Value);
            var u = Regex.Match(h, "[?&]u=a1([^&]+)");
            if (u.Success)
            {
                try { h = Encoding.UTF8.GetString(Convert.FromBase64String(Pad(u.Groups[1].Value.Replace('-', '+').Replace('_', '/')))); }
                catch { }
            }
            if (h.StartsWith("http") && !urls.Contains(h)) urls.Add(h);
            if (urls.Count >= n) break;
        }
        return urls;
    }

    static async Task<List<string>> Wiki(string q, int n)
    {
        var res = new List<string>();
        foreach (var lang in new[] { "ru", "en" })
        {
            try
            {
                var json = await Wp.GetStringAsync($"https://{lang}.wikipedia.org/w/api.php?action=query&list=search&srsearch={Uri.EscapeDataString(q)}&srlimit={n}&format=json");
                using var d = JsonDocument.Parse(json);
                foreach (var s in d.RootElement.GetProperty("query").GetProperty("search").EnumerateArray())
                    res.Add($"https://{lang}.wikipedia.org/wiki/" + Uri.EscapeDataString(s.GetProperty("title").GetString()!.Replace(' ', '_')));
            }
            catch { }
            if (res.Count > 0) break;
        }
        return res;
    }

    public static async Task<string> Page(string url)
    {
        var w = Regex.Match(url, "https://(\\w+)\\.wikipedia\\.org/wiki/(.+)");
        if (w.Success)
        {
            var json = await Wp.GetStringAsync($"https://{w.Groups[1].Value}.wikipedia.org/w/api.php?action=query&prop=extracts&explaintext=1&format=json&titles={w.Groups[2].Value}");
            using var d = JsonDocument.Parse(json);
            var page = d.RootElement.GetProperty("query").GetProperty("pages").EnumerateObject().First().Value;
            return Regex.Replace(page.GetProperty("extract").GetString() ?? "", "\\s+", " ").Trim();
        }

        var html = await Http.GetStringAsync(url);
        html = Regex.Replace(html, "<(script|style|nav|footer|header)[\\s\\S]*?</\\1>", " ", RegexOptions.IgnoreCase);
        html = Regex.Replace(html, "<[^>]+>", " ");
        html = WebUtility.HtmlDecode(html);
        return Regex.Replace(html, "\\s+", " ").Trim();
    }
}
