using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Text.Json;

// Связь с локальной моделью через Ollama (http://localhost:11434)
static class Ollama
{
    public const string EmbedModel = "nomic-embed-text";

    static readonly HttpClient Http = new()
    {
        BaseAddress = new Uri("http://localhost:11434"),
        Timeout = Timeout.InfiniteTimeSpan
    };

    public static async Task<List<string>> Models()
    {
        var doc = await Http.GetFromJsonAsync<JsonElement>("/api/tags");
        return doc.GetProperty("models").EnumerateArray()
                  .Select(m => m.GetProperty("name").GetString()!).ToList();
    }

    public static async IAsyncEnumerable<string> Chat(
        string model, List<(string role, string content)> msgs,
        [EnumeratorCancellation] CancellationToken ct = default,
        bool json = false, int numCtx = 8192, double temp = 0.7)
    {
        var body = new Dictionary<string, object?>
        {
            ["model"] = model,
            ["stream"] = true,
            ["options"] = new { num_ctx = numCtx, temperature = temp },
            ["messages"] = msgs.Select(m => new { m.role, m.content }).ToList()
        };
        if (json) body["format"] = "json";   // модель обязана вернуть корректный JSON
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/chat") { Content = JsonContent.Create(body) };
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync(ct));
        string? line;
        while ((line = await reader.ReadLineAsync(ct)) != null)
        {
            if (line.Length == 0) continue;
            using var j = JsonDocument.Parse(line);
            if (j.RootElement.TryGetProperty("message", out var m) &&
                m.TryGetProperty("content", out var c))
                yield return c.GetString() ?? "";
        }
    }

    public static async Task<float[]> Embed(string text)
    {
        var r = await Http.PostAsJsonAsync("/api/embed", new { model = EmbedModel, input = text });
        r.EnsureSuccessStatusCode();
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        return j.GetProperty("embeddings")[0].EnumerateArray().Select(x => x.GetSingle()).ToArray();
    }

    // Один вопрос к модели с полным ответом одной строкой
    public static async Task<string> Ask(string model, string system, string user)
    {
        var msgs = new List<(string role, string content)> { ("system", system), ("user", user) };
        var sb = new System.Text.StringBuilder();
        await foreach (var t in Chat(model, msgs)) sb.Append(t);
        return sb.ToString().Trim();
    }

    // Полный ответ модели одной строкой (для агента). json=true заставляет модель отвечать JSON-ом.
    public static async Task<string> Complete(string model, List<(string role, string content)> msgs,
        bool json = false, int numCtx = 8192, double temp = 0.4, CancellationToken ct = default)
    {
        var sb = new System.Text.StringBuilder();
        await foreach (var t in Chat(model, msgs, ct, json, numCtx, temp)) sb.Append(t);
        return sb.ToString().Trim();
    }

    // Вопрос по картинке (скриншоту). Работает с моделями, которые умеют изображения (например gemma3).
    public static async Task<string> Vision(string model, string prompt, string pngBase64, CancellationToken ct = default)
    {
        var body = new
        {
            model,
            stream = false,
            options = new { num_ctx = 8192, temperature = 0.2 },
            messages = new[] { new { role = "user", content = prompt, images = new[] { pngBase64 } } }
        };
        var r = await Http.PostAsJsonAsync("/api/chat", body, ct);
        r.EnsureSuccessStatusCode();
        var j = await r.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
        return j.GetProperty("message").GetProperty("content").GetString() ?? "";
    }
}
