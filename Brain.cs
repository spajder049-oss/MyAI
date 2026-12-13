// «Самообучение»: ИИ ищет в интернете, читает страницы и запоминает найденное
static class Brain
{
    static IEnumerable<string> Chunks(string text, int size = 900, int max = 6)
    {
        for (int i = 0, c = 0; i < text.Length && c < max; i += size, c++)
        {
            var s = text.Substring(i, Math.Min(size, text.Length - i));
            if (s.Length > 80) yield return s;
        }
    }

    public static async Task<List<Item>> Learn(string query, int pages = 2)
    {
        var got = new List<Item>();
        foreach (var url in await Web.Search(query, pages))
        {
            try
            {
                var text = await Web.Page(url);
                foreach (var ch in Chunks(text)) got.Add(await Store.Add(ch, url));
            }
            catch { }
        }
        Store.Save();
        return got;
    }

    public static async Task<string> BuildContext(string q, bool web, Action<string> status)
    {
        var ctx = new List<Item>();
        if (web)
        {
            status("Ищу в интернете...");
            ctx.AddRange((await Learn(q, 2)).Take(4));
        }
        try
        {
            var qv = await Ollama.Embed(q);
            foreach (var i in Store.Find(qv)) if (!ctx.Contains(i)) ctx.Add(i);
        }
        catch { }
        return string.Join("\n\n", ctx.Select(i => $"[{i.Source}]\n{i.Text}"));
    }
}
