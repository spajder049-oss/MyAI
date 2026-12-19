using System.Net.Http.Json;
using System.Text.Json;

// Fabric и моды (Simple Voice Chat, Fabric API): установка для клиента Akvin Client и для своего мира
static class Fabric
{
    static readonly HttpClient Http = Make();

    static HttpClient Make()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("AkvinClient/1.0 (local helper)");
        return h;
    }

    static async Task<string> Latest(string what)
    {
        var j = await Http.GetFromJsonAsync<JsonElement>("https://meta.fabricmc.net/v2/versions/" + what);
        foreach (var e in j.EnumerateArray())
            if (e.TryGetProperty("stable", out var s) && s.GetBoolean()) return e.GetProperty("version").GetString()!;
        return j[0].GetProperty("version").GetString()!;
    }

    static async Task Download(string url, string dest)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        resp.EnsureSuccessStatusCode();
        await using (var fs = File.Create(dest + ".part")) await resp.Content.CopyToAsync(fs);
        File.Move(dest + ".part", dest, true);
    }

    // Мод с Modrinth под нужную версию игры. Старые версии этого же мода удаляются.
    public static async Task<string> Mod(string slug, string filePrefix, string mc, string destDir, Action<string> log)
    {
        Directory.CreateDirectory(destDir);
        var url = "https://api.modrinth.com/v2/project/" + slug + "/version?loaders=" + Uri.EscapeDataString("[\"fabric\"]")
                  + "&game_versions=" + Uri.EscapeDataString("[\"" + mc + "\"]");
        var arr = await Http.GetFromJsonAsync<JsonElement>(url);
        if (arr.GetArrayLength() == 0)
            throw new InvalidOperationException($"Мод «{slug}» ещё не вышел для Minecraft {mc} (Fabric). Выберите более раннюю версию игры, например 1.21.1.");
        JsonElement chosen = default;
        bool have = false;
        foreach (var f in arr[0].GetProperty("files").EnumerateArray())
        {
            bool primary = f.TryGetProperty("primary", out var pr) && pr.GetBoolean();
            if (!have || primary) { chosen = f; have = true; }
        }
        var name = chosen.GetProperty("filename").GetString()!;
        foreach (var old in Directory.GetFiles(destDir, filePrefix + "*.jar"))
            if (!string.Equals(Path.GetFileName(old), name, StringComparison.OrdinalIgnoreCase)) { try { File.Delete(old); } catch { } }
        var dest = Path.Combine(destDir, name);
        if (!File.Exists(dest))
        {
            log("Скачиваю мод " + name + "...");
            await Download(chosen.GetProperty("url").GetString()!, dest);
        }
        return name;
    }

    // Клиент: профиль Fabric (описание версии) + Fabric API + Simple Voice Chat в папку mods клиента
    public static async Task<string> InstallClientVoice(string mc, Action<string> log)
    {
        var loader = await Latest("loader");
        var json = await Http.GetStringAsync($"https://meta.fabricmc.net/v2/versions/loader/{mc}/{loader}/profile/json");
        using var doc = JsonDocument.Parse(json);
        var id = doc.RootElement.GetProperty("id").GetString()!;
        var dir = Path.Combine(RealClient.MinecraftDir, "versions", id);
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(Path.Combine(dir, id + ".json"), json);
        var mods = Path.Combine(RealClient.GameDir, "mods");
        await Mod("fabric-api", "fabric-api", mc, mods, log);
        await Mod("simple-voice-chat", "voicechat", mc, mods, log);
        return id;
    }

    // Свой мир: сервер Fabric + Fabric API + Simple Voice Chat. Возвращает путь к jar для запуска.
    public static async Task<string> InstallServerVoice(string mc, string serverDir, Action<string> log)
    {
        Directory.CreateDirectory(serverDir);
        var loader = await Latest("loader");
        var installer = await Latest("installer");
        var jar = Path.Combine(serverDir, $"fabric-server-{mc}.jar");
        if (!File.Exists(jar))
        {
            log("Скачиваю сервер Fabric для " + mc + "...");
            await Download($"https://meta.fabricmc.net/v2/versions/loader/{mc}/{loader}/{installer}/server/jar", jar);
        }
        var mods = Path.Combine(serverDir, "mods");
        await Mod("fabric-api", "fabric-api", mc, mods, log);
        await Mod("simple-voice-chat", "voicechat", mc, mods, log);
        return jar;
    }
}
