using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Настоящий клиент Minecraft под названием «Akvin Client»: запускает уже установленную у вас версию игры
// (скачанную официальным лаунчером). Управляете вы сами: это и есть «перехват управления».
static class RealClient
{
    public static string MinecraftDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft");
    public static string GameDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Akvin", "client");
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };

    // ---------- установленные версии ----------
    static int[] Nums(string s) => Regex.Matches(s, @"\d+").Select(m => int.TryParse(m.Value, out var n) ? n : 0).ToArray();

    static int Cmp(string a, string b)
    {
        var x = Nums(a); var y = Nums(b);
        for (int i = 0; i < Math.Max(x.Length, y.Length); i++)
        {
            int p = i < x.Length ? x[i] : 0, q = i < y.Length ? y[i] : 0;
            if (p != q) return p.CompareTo(q);
        }
        return string.CompareOrdinal(a, b);
    }

    public static List<string> InstalledVersions()
    {
        var list = new List<string>();
        var vd = Path.Combine(MinecraftDir, "versions");
        if (!Directory.Exists(vd)) return list;
        foreach (var d in Directory.GetDirectories(vd))
        {
            var id = Path.GetFileName(d);
            if (File.Exists(Path.Combine(d, id + ".json"))) list.Add(id);
        }
        list.Sort((a, b) => Cmp(b, a));
        return list;
    }

    // ---------- чтение описания версии (с наследованием, как у Fabric) ----------
    sealed class Resolved
    {
        public string Id = "", MainClass = "", AssetsId = "", JarId = "", Legacy = "", JavaComponent = "";
        public List<JsonElement> Libs = new(), Jvm = new(), Game = new();
    }

    static JsonElement Read(string id)
    {
        var f = Path.Combine(MinecraftDir, "versions", id, id + ".json");
        if (!File.Exists(f))
            throw new FileNotFoundException("Версия не установлена: " + id + ". Запустите её один раз в официальном лаунчере Minecraft (кнопка «Играть»).");
        using var d = JsonDocument.Parse(File.ReadAllText(f));
        return d.RootElement.Clone();
    }

    static void Merge(string id, Resolved r, bool top)
    {
        var j = Read(id);
        if (j.TryGetProperty("inheritsFrom", out var p) && p.ValueKind == JsonValueKind.String) Merge(p.GetString()!, r, false);
        if (top) r.Id = id;
        if (File.Exists(Path.Combine(MinecraftDir, "versions", id, id + ".jar")) || r.JarId.Length == 0) r.JarId = id;
        if (j.TryGetProperty("jar", out var jarProp) && jarProp.ValueKind == JsonValueKind.String) r.JarId = jarProp.GetString()!;
        if (j.TryGetProperty("mainClass", out var mc) && mc.ValueKind == JsonValueKind.String) r.MainClass = mc.GetString()!;
        if (j.TryGetProperty("assets", out var a) && a.ValueKind == JsonValueKind.String) r.AssetsId = a.GetString()!;
        else if (j.TryGetProperty("assetIndex", out var ai) && ai.TryGetProperty("id", out var aid)) r.AssetsId = aid.GetString() ?? r.AssetsId;
        if (j.TryGetProperty("javaVersion", out var jv) && jv.TryGetProperty("component", out var comp)) r.JavaComponent = comp.GetString() ?? "";
        if (j.TryGetProperty("libraries", out var libs)) foreach (var l in libs.EnumerateArray()) r.Libs.Add(l);
        if (j.TryGetProperty("arguments", out var args))
        {
            if (args.TryGetProperty("jvm", out var jvm)) foreach (var x in jvm.EnumerateArray()) r.Jvm.Add(x);
            if (args.TryGetProperty("game", out var game)) foreach (var x in game.EnumerateArray()) r.Game.Add(x);
        }
        if (j.TryGetProperty("minecraftArguments", out var ma) && ma.ValueKind == JsonValueKind.String) r.Legacy = ma.GetString()!;
    }

    static bool RulesOk(JsonElement rules, Dictionary<string, bool> features)
    {
        bool allowed = false;
        foreach (var rule in rules.EnumerateArray())
        {
            bool match = true;
            if (rule.TryGetProperty("os", out var os))
            {
                if (os.TryGetProperty("name", out var n) && n.GetString() != "windows") match = false;
                if (os.TryGetProperty("arch", out var a) && a.GetString() == "x86" && Environment.Is64BitOperatingSystem) match = false;
                if (os.TryGetProperty("version", out var v) && !Regex.IsMatch(Environment.OSVersion.Version.ToString(), v.GetString() ?? "")) match = false;
            }
            if (rule.TryGetProperty("features", out var fs))
            {
                foreach (var f in fs.EnumerateObject())
                {
                    features.TryGetValue(f.Name, out var have);
                    if (have != (f.Value.ValueKind == JsonValueKind.True)) match = false;
                }
            }
            if (match) allowed = rule.GetProperty("action").GetString() == "allow";
        }
        return allowed;
    }

    // ---------- библиотеки ----------
    static string MavenPath(string name)
    {
        var ext = "jar";
        int at = name.IndexOf('@');
        if (at >= 0) { ext = name.Substring(at + 1); name = name.Substring(0, at); }
        var p = name.Split(':');
        var g = p[0].Replace('.', '/');
        var cls = p.Length > 3 ? "-" + p[3] : "";
        return $"{g}/{p[1]}/{p[2]}/{p[1]}-{p[2]}{cls}.{ext}";
    }

    static string LibPath(JsonElement lib)
    {
        if (lib.TryGetProperty("downloads", out var d) && d.TryGetProperty("artifact", out var a) && a.TryGetProperty("path", out var pp))
            return pp.GetString()!;
        return MavenPath(lib.GetProperty("name").GetString()!);
    }

    static string? LibUrl(JsonElement lib, string path)
    {
        if (lib.TryGetProperty("downloads", out var d) && d.TryGetProperty("artifact", out var a) && a.TryGetProperty("url", out var u) && (u.GetString() ?? "").Length > 0)
            return u.GetString();
        if (lib.TryGetProperty("url", out var bu) && bu.ValueKind == JsonValueKind.String)
            return bu.GetString()!.TrimEnd('/') + "/" + path;
        return null;
    }

    static async Task<string> Ensure(string root, string rel, string? url, Action<string> log)
    {
        var file = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(file)) return file;
        if (url == null)
            throw new FileNotFoundException("Не найдена библиотека: " + rel + ". Запустите эту версию в официальном лаунчере, он докачает файлы.");
        log("Скачиваю " + Path.GetFileName(file) + "...");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var data = await Http.GetByteArrayAsync(url);
        await File.WriteAllBytesAsync(file, data);
        return file;
    }

    static void ExtractNatives(string jar, string dest)
    {
        using var z = ZipFile.OpenRead(jar);
        foreach (var e in z.Entries)
        {
            if (e.FullName.EndsWith("/") || e.FullName.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase)) continue;
            try { e.ExtractToFile(Path.Combine(dest, Path.GetFileName(e.FullName)), true); } catch { }
        }
    }

    static async Task<(string classpath, string natives)> Prepare(Resolved r, Action<string> log)
    {
        var libDir = Path.Combine(MinecraftDir, "libraries");
        var natives = Path.Combine(Path.GetTempPath(), "akvin_natives_" + r.Id);
        Directory.CreateDirectory(natives);
        var seen = new Dictionary<string, string>();
        var order = new List<string>();
        var none = new Dictionary<string, bool>();
        foreach (var lib in r.Libs)
        {
            if (lib.TryGetProperty("rules", out var rules) && !RulesOk(rules, none)) continue;
            var name = lib.GetProperty("name").GetString() ?? "";
            if (lib.TryGetProperty("natives", out var nat) && nat.TryGetProperty("windows", out var cls))
            {
                var c = (cls.GetString() ?? "").Replace("${arch}", Environment.Is64BitOperatingSystem ? "64" : "32");
                if (lib.TryGetProperty("downloads", out var dl) && dl.TryGetProperty("classifiers", out var cl) && cl.TryGetProperty(c, out var item))
                {
                    var path = item.GetProperty("path").GetString()!;
                    var url = item.TryGetProperty("url", out var uu) ? uu.GetString() : null;
                    ExtractNatives(await Ensure(libDir, path, url, log), natives);
                }
                continue;
            }
            var rel = LibPath(lib);
            var file = await Ensure(libDir, rel, LibUrl(lib, rel), log);
            var parts = name.Split(':');
            var key = parts.Length >= 2 ? parts[0] + ":" + parts[1] + (parts.Length > 3 ? ":" + parts[3] : "") : name;
            if (!seen.ContainsKey(key)) order.Add(key);
            seen[key] = file;
        }
        var jar = Path.Combine(MinecraftDir, "versions", r.JarId, r.JarId + ".jar");
        if (!File.Exists(jar)) throw new FileNotFoundException("Нет файла игры: " + jar + ". Запустите эту версию в официальном лаунчере.");
        var cp = string.Join(";", order.Select(k => seen[k]).Append(jar));
        return (cp, natives);
    }

    // ---------- аргументы запуска ----------
    static string Sub(string s, Dictionary<string, string> vars) =>
        Regex.Replace(s, @"\$\{([^}]+)\}", m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : "");

    static List<string> Expand(List<JsonElement> list, Dictionary<string, string> vars, Dictionary<string, bool> features)
    {
        var o = new List<string>();
        foreach (var e in list)
        {
            if (e.ValueKind == JsonValueKind.String) { o.Add(Sub(e.GetString()!, vars)); continue; }
            if (e.ValueKind != JsonValueKind.Object) continue;
            if (e.TryGetProperty("rules", out var rules) && !RulesOk(rules, features)) continue;
            if (!e.TryGetProperty("value", out var v)) continue;
            if (v.ValueKind == JsonValueKind.String) o.Add(Sub(v.GetString()!, vars));
            else if (v.ValueKind == JsonValueKind.Array) foreach (var x in v.EnumerateArray()) o.Add(Sub(x.GetString() ?? "", vars));
        }
        return o;
    }

    static string OfflineUuid(string name)
    {
        var h = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        h[6] = (byte)((h[6] & 0x0f) | 0x30);
        h[8] = (byte)((h[8] & 0x3f) | 0x80);
        return Convert.ToHexString(h).ToLowerInvariant();
    }

    static string FindJava(Resolved r)
    {
        // 1) Java, которую скачал официальный лаунчер именно для этой версии игры
        var rt = Path.Combine(MinecraftDir, "runtime");
        if (r.JavaComponent.Length > 0 && Directory.Exists(Path.Combine(rt, r.JavaComponent)))
        {
            var f = Directory.GetFiles(Path.Combine(rt, r.JavaComponent), "javaw.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (f != null) return f;
        }
        // 2) Java, поставленная установщиком Akvin
        foreach (var root in new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Eclipse Adoptium"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Java"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Eclipse Adoptium")
        })
        {
            if (!Directory.Exists(root)) continue;
            var f = Directory.GetFiles(root, "javaw.exe", SearchOption.AllDirectories).OrderByDescending(x => x).FirstOrDefault();
            if (f != null) return f;
        }
        return "javaw";
    }

    // ---------- запуск ----------
    public static async Task<Process> Launch(string versionId, string nick, string? host, int port, Action<string> log, int memGb = 3)
    {
        var r = new Resolved();
        Merge(versionId, r, true);
        if (r.MainClass.Length == 0) throw new InvalidDataException("В описании версии нет главного класса.");
        bool join = host != null;
        var features = new Dictionary<string, bool>
        {
            ["is_demo_user"] = false,
            ["has_custom_resolution"] = false,
            ["has_quick_plays_support"] = join,
            ["is_quick_play_singleplayer"] = false,
            ["is_quick_play_multiplayer"] = join,
            ["is_quick_play_realms"] = false
        };
        log("Проверяю файлы игры...");
        var (cp, natives) = await Prepare(r, log);
        Directory.CreateDirectory(GameDir);
        Directory.CreateDirectory(Path.Combine(GameDir, "mods"));
        var assets = Path.Combine(MinecraftDir, "assets");
        var vars = new Dictionary<string, string>
        {
            ["auth_player_name"] = nick,
            ["version_name"] = r.Id,
            ["game_directory"] = GameDir,
            ["assets_root"] = assets,
            ["assets_index_name"] = r.AssetsId,
            ["auth_uuid"] = OfflineUuid(nick),
            ["auth_access_token"] = "0",
            ["clientid"] = "0",
            ["auth_xuid"] = "0",
            ["user_type"] = "legacy",
            ["version_type"] = "Akvin Client",
            ["user_properties"] = "{}",
            ["game_assets"] = assets,
            ["launcher_name"] = "Akvin Client",
            ["launcher_version"] = "1.0",
            ["natives_directory"] = natives,
            ["classpath"] = cp,
            ["classpath_separator"] = ";",
            ["library_directory"] = Path.Combine(MinecraftDir, "libraries"),
            ["resolution_width"] = "1280",
            ["resolution_height"] = "720",
            ["quickPlayMultiplayer"] = join ? $"{host}:{port}" : "",
            ["quickPlayPath"] = "",
            ["quickPlaySingleplayer"] = "",
            ["quickPlayRealms"] = ""
        };
        var jvm = Expand(r.Jvm, vars, features);
        if (jvm.Count == 0) { jvm.Add("-Djava.library.path=" + natives); jvm.Add("-cp"); jvm.Add(cp); }
        var game = r.Game.Count > 0
            ? Expand(r.Game, vars, features)
            : Sub(r.Legacy, vars).Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (join && !game.Any(a => a.StartsWith("--quickPlay")) && !game.Contains("--server"))
        {
            game.Add("--server"); game.Add(host!);
            game.Add("--port"); game.Add(port.ToString());
        }

        var java = FindJava(r);
        var psi = new ProcessStartInfo(java)
        {
            WorkingDirectory = GameDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add($"-Xmx{memGb}G");
        psi.ArgumentList.Add("-Xms512m");
        foreach (var a in jvm) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add(r.MainClass);
        foreach (var a in game) psi.ArgumentList.Add(a);

        log($"Запускаю Akvin Client (Java: {java})...");
        var p = Process.Start(psi)!;
        var sw = new StreamWriter(Path.Combine(GameDir, "launch.log"), false, new UTF8Encoding(false)) { AutoFlush = true };
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (sw) sw.WriteLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (sw) sw.WriteLine(e.Data); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        return p;
    }

    public static string LogTail(int lines = 14)
    {
        try
        {
            var f = Path.Combine(GameDir, "launch.log");
            return File.Exists(f) ? string.Join("\n", File.ReadAllLines(f).TakeLast(lines)) : "";
        }
        catch { return ""; }
    }

    // ---------- Akvin пишет в чат игры (клавиатурой в окно клиента) ----------
    public static async Task<string> SendChat(string text, CancellationToken ct)
    {
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        var ps = string.Join("\n", new[]
        {
            "Add-Type -AssemblyName System.Windows.Forms",
            "$p0=[System.Windows.Forms.Cursor]::Position; if($p0.X -le 2 -and $p0.Y -le 2){'FAILSAFE';exit}",
            "$ok=(New-Object -ComObject WScript.Shell).AppActivate('Minecraft')",
            "if(-not $ok){'NOWINDOW';exit}",
            "Start-Sleep -Milliseconds 400",
            "[System.Windows.Forms.SendKeys]::SendWait('t')",
            "Start-Sleep -Milliseconds 300",
            "$t=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" + b64 + "'))",
            "Set-Clipboard -Value $t",
            "Start-Sleep -Milliseconds 120",
            "[System.Windows.Forms.SendKeys]::SendWait('^v')",
            "Start-Sleep -Milliseconds 200",
            "[System.Windows.Forms.SendKeys]::SendWait('{ENTER}')",
            "'ok'"
        });
        var (_, o) = await Sh.RunPs(ps, null, 30, ct);
        return o.Contains("FAILSAFE") ? "FAILSAFE" : o.Contains("NOWINDOW") ? "NOWINDOW" : "ok";
    }
}
