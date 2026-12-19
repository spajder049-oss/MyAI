using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

enum Autonomy { AskAlways = 0, SafeAuto = 1, Free = 2 }

// Инструменты агента: файлы, команды, сайты, экран, мышь и клавиатура, Unity.
// Опасное делается только с разрешения пользователя, а часть команд запрещена всегда.
class AgentTools
{
    public string Workspace = "";
    public Autonomy Mode = Autonomy.AskAlways;
    public bool AllowAll;     // «разрешить всё до конца задачи» (запрещённое всё равно запрещено)
    public bool GuiAllowed;
    public string Model = "", CoderModel = "";
    public Func<string, Task<bool>> Confirm = _ => Task.FromResult(false);
    public Func<string, Task<string>> AskUser = _ => Task.FromResult("");
    public Action<string> Log = _ => { };

    double scale = 1;
    int shotLeft, shotTop;

    bool Auto => Mode >= Autonomy.SafeAuto;
    bool Free => Mode == Autonomy.Free;

    // ---------- вспомогательное ----------
    static string Str(JsonElement a, string k, string def = "")
    {
        if (a.ValueKind != JsonValueKind.Object || !a.TryGetProperty(k, out var v)) return def;
        return v.ValueKind == JsonValueKind.String ? (v.GetString() ?? def) : v.ToString();
    }
    static int Int(JsonElement a, string k, int def = 0) => int.TryParse(Str(a, k), out var n) ? n : def;
    static string Cut(string s, int n) => s.Length <= n ? s : s.Substring(0, n) + $"\n...(обрезано, всего {s.Length} символов)";

    public string Resolve(string p)
    {
        p = (p ?? "").Trim().Trim('"');
        if (p.Length == 0) p = ".";
        return Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(Workspace, p));
    }

    bool InWorkspace(string full)
    {
        var ws = Workspace.TrimEnd(Path.DirectorySeparatorChar);
        var f = full.TrimEnd(Path.DirectorySeparatorChar);
        return string.Equals(f, ws, StringComparison.OrdinalIgnoreCase) ||
               f.StartsWith(ws + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // Папки, которые нельзя удалять и переписывать целиком
    static bool Protected(string full)
    {
        var f = full.TrimEnd(Path.DirectorySeparatorChar);
        if (f.Length <= 3) return true;   // корень диска
        var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (win.Length > 0 && f.StartsWith(win, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var sf in new[]
        {
            Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.System,
            Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData
        })
        {
            var r = Environment.GetFolderPath(sf).TrimEnd(Path.DirectorySeparatorChar);
            if (r.Length > 0 && string.Equals(f, r, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    async Task<bool> Allow(string what, bool needAsk)
    {
        if (!needAsk || AllowAll) return true;
        return await Confirm(what);
    }

    // ---------- запрещённые команды ----------
    static readonly string[] BlockedPatterns =
    {
        @"format-volume", @"\bformat\s+[a-z]:", @"diskpart", @"bcdedit", @"\bvssadmin\b", @"\bcipher\s+/w",
        @"reg(\.exe)?\s+(delete|add|import)", @"\bshutdown\b", @"restart-computer", @"stop-computer",
        @"\bnet\s+(user|localgroup)\b", @"set-mppreference", @"disable-windowsoptionalfeature", @"\bsc(\.exe)?\s+(delete|config)\b",
        @"(iex|invoke-expression)[^|;]*(downloadstring|invoke-webrequest|iwr|curl|wget)",
        @"(downloadstring|invoke-webrequest|iwr|curl|wget)[^|;]*\|\s*(iex|invoke-expression)",
        @"-verb\s+runas", @"\bschtasks\b.*\b/create\b", @"new-scheduledtask", @"remove-item[^|;]*\s[a-z]:\\?(\s|$)",
        @"(rd|rmdir|del|erase|rm|remove-item)\b[^|;]*(c:\\windows|c:\\users\\?(\s|$)|%userprofile%\\?(\s|$)|\$env:userprofile\\?(\s|$)|\\\*\.\*)"
    };

    static string? Blocked(string cmd)
    {
        foreach (var p in BlockedPatterns)
            if (Regex.IsMatch(cmd, p, RegexOptions.IgnoreCase)) return "команда может навредить системе (" + p + ")";
        return null;
    }

    static bool ReadOnlyCmd(string cmd)
    {
        if (!Regex.IsMatch(cmd, @"^\s*(dir|ls|Get-ChildItem|gci|Get-Content|gc|type|cat|echo|Write-Output|Get-Date|whoami|hostname|systeminfo|Get-Process|tasklist|ipconfig|where|Get-Command|Test-Path|Get-Item|Get-ComputerInfo|Get-PSDrive|dotnet\s+--(version|list-sdks|info)|node\s+--version|npm\s+--version|java\s+-version|git\s+(status|log))\b", RegexOptions.IgnoreCase))
            return false;
        return !Regex.IsMatch(cmd, @"[;&>`]|\$\(|\|\s*(iex|invoke-expression|sh|bash|cmd|powershell)\b|Remove-|Set-|New-|Start-|Stop-|Out-File|Add-Content|Invoke-|Move-|Copy-|Rename-|Clear-|\bdel\b|\brm\b|\bmkdir\b", RegexOptions.IgnoreCase);
    }

    // ---------- главный вход ----------
    public async Task<string> Execute(string tool, JsonElement a, CancellationToken ct)
    {
        switch ((tool ?? "").ToLowerInvariant())
        {
            case "list_dir": return ListDir(Resolve(Str(a, "path", ".")));
            case "read_file": return ReadFile(Resolve(Str(a, "path")));
            case "write_file": return await WriteFile(Resolve(Str(a, "path")), Str(a, "content"));
            case "write_code": return await WriteCode(Str(a, "path"), Str(a, "spec"), ct);
            case "make_dir": return await MakeDir(Resolve(Str(a, "path")));
            case "delete": return await Delete(Resolve(Str(a, "path")));
            case "run_cmd": return await RunCmd(Str(a, "command"), ct);
            case "open": return await Open(Str(a, "target"));
            case "web_search": return await WebSearch(Str(a, "query"));
            case "web_fetch": return Cut(await Web.Page(Str(a, "url")), 6000);
            case "list_windows": return await ListWindows(ct);
            case "screenshot": return await Screenshot(Str(a, "question", "Опиши, что на экране."), ct);
            case "click": return await Click(Int(a, "x"), Int(a, "y"), Str(a, "button", "left"), ct);
            case "type_text": return await TypeText(Str(a, "text"), ct);
            case "press_keys": return await PressKeys(Str(a, "keys"), ct);
            case "focus_window": return await FocusWindow(Str(a, "title"), ct);
            case "unity_status": return UnityStatus();
            case "unity_new_project": return await UnityNew(Str(a, "name", "AkvinGame"), Str(a, "template", "empty"));
            case "unity_compile": return await UnityCompile(Str(a, "project"), ct);
            case "unity_build": return await UnityBuild(Str(a, "project"), ct);
            case "unity_open": return await UnityOpen(Str(a, "project"));
            case "unity_run": return await UnityRun(Str(a, "project"));
            case "ask_user": return "Ответ пользователя: " + await AskUser(Str(a, "question"));
            default:
                return "Неизвестный инструмент: " + tool + ". Доступны: list_dir, read_file, write_file, write_code, make_dir, delete, run_cmd, open, web_search, web_fetch, list_windows, screenshot, click, type_text, press_keys, focus_window, unity_status, unity_new_project, unity_compile, unity_build, unity_open, unity_run, ask_user.";
        }
    }

    // ---------- файлы ----------
    string ListDir(string full)
    {
        if (!Directory.Exists(full)) return "Папки нет: " + full;
        var sb = new StringBuilder("Содержимое " + full + ":\n");
        int n = 0;
        foreach (var d in Directory.GetDirectories(full)) { if (n++ >= 120) break; sb.AppendLine("[папка] " + Path.GetFileName(d)); }
        foreach (var f in Directory.GetFiles(full)) { if (n++ >= 120) break; sb.AppendLine(Path.GetFileName(f) + "  (" + new FileInfo(f).Length + " байт)"); }
        if (n == 0) sb.AppendLine("(пусто)");
        return sb.ToString();
    }

    string ReadFile(string full)
    {
        if (!File.Exists(full)) return "Файла нет: " + full;
        var len = new FileInfo(full).Length;
        if (len > 2_000_000) return "Файл слишком большой для чтения: " + len + " байт";
        return Cut(File.ReadAllText(full), 12000);
    }

    async Task<string> WriteFile(string full, string content)
    {
        if (Protected(full)) return "Отказ: защищённая папка.";
        bool inside = InWorkspace(full);
        if (!await Allow($"Записать файл:\n{full}\n({content.Length} символов)", !(inside && Auto)))
            return "Пользователь отклонил запись.";
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, content, new UTF8Encoding(false));
        return $"Файл записан: {full} ({content.Length} символов)";
    }

    async Task<string> MakeDir(string full)
    {
        if (Protected(full)) return "Отказ: защищённая папка.";
        if (!await Allow("Создать папку:\n" + full, !(InWorkspace(full) && Auto))) return "Пользователь отклонил.";
        Directory.CreateDirectory(full);
        return "Папка готова: " + full;
    }

    async Task<string> Delete(string full)
    {
        if (Protected(full)) return "Отказ: эту папку удалять нельзя.";
        if (!File.Exists(full) && !Directory.Exists(full)) return "Нет такого пути: " + full;
        bool free = Free && InWorkspace(full);
        if (!free && !await Confirm("УДАЛИТЬ (насовсем):\n" + full)) return "Пользователь отклонил удаление.";
        if (Directory.Exists(full)) Directory.Delete(full, true); else File.Delete(full);
        return "Удалено: " + full;
    }

    // ---------- код пишет отдельная модель ----------
    async Task<string> WriteCode(string rel, string spec, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(rel)) return "Не указан путь файла.";
        var full = Resolve(rel);
        if (Protected(full)) return "Отказ: защищённая папка.";
        if (!await Allow($"Записать код в файл:\n{full}", !(InWorkspace(full) && Auto))) return "Пользователь отклонил запись.";

        var existing = File.Exists(full) ? File.ReadAllText(full) : "";
        var sb = new StringBuilder();
        sb.AppendLine($"Файл: {rel}");
        sb.AppendLine("Задача: " + spec);
        if (existing.Length > 0)
            sb.AppendLine("\nТекущее содержимое файла (измени его согласно задаче и верни файл ЦЕЛИКОМ):\n```\n" + Cut(existing, 9000) + "\n```");
        bool unity = full.Replace('\\', '/').Contains("/Assets/", StringComparison.OrdinalIgnoreCase);
        if (unity)
        {
            sb.AppendLine("\nЭто скрипт игры в проекте Unity. Условия:");
            sb.AppendLine("- Только UnityEngine и стандартная библиотека .NET. Никаких пакетов: без UnityEngine.UI, TextMeshPro, Input System, URP, Cinemachine.");
            sb.AppendLine("- Ввод старый: Input.GetKey, Input.GetAxisRaw, Input.GetMouseButton, Input.mousePosition. Интерфейс только через OnGUI.");
            sb.AppendLine("- Сцена строится кодом: класс MonoBehaviour со static-методом [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)], который создаёт GameObject с этим компонентом. Файлов-ассетов нет.");
            sb.AppendLine("- Помощники из AkvinKit.cs: Akv.Quad(Color, Vector2 pos, Vector2 size, string name, int order) делает цветной прямоугольник (2D); Akv.Cam2D(float size, Color? bg) настраивает 2D-камеру; Akv.Label(Rect, string, int size, Color?) пишет текст в OnGUI. 3D-объекты: GameObject.CreatePrimitive.");
            sb.AppendLine("- Для физики скорости Rigidbody2D используй #if UNITY_6000_0_OR_NEWER linearVelocity #else velocity #endif.");
            sb.AppendLine("- Не повторяй имена классов, которые уже есть в проекте.");
            var ctx = ProjectContext(full);
            if (ctx.Length > 0) sb.AppendLine("\nДругие файлы проекта (для справки):\n" + ctx);
        }
        var sys = "Ты опытный программист. Напиши полный рабочий код файла по описанию. Верни ТОЛЬКО код одним блоком ``` без объяснений до и после. Код должен компилироваться без ошибок.";
        var reply = await Ollama.Complete(CoderModel.Length > 0 ? CoderModel : Model,
            new List<(string role, string content)> { ("system", sys), ("user", sb.ToString()) },
            numCtx: 16384, temp: 0.2, ct: ct);
        var m = Regex.Match(reply, @"```[a-zA-Z#+]*\r?\n(.*?)```", RegexOptions.Singleline);
        var code = (m.Success ? m.Groups[1].Value : reply).Trim('\r', '\n');
        if (string.IsNullOrWhiteSpace(code)) return "Модель не вернула код.";
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, code + "\n", new UTF8Encoding(false));
        return $"Записано {code.Split('\n').Length} строк в {rel}. Если это проект Unity, теперь вызови unity_compile.";
    }

    // Краткая справка по другим скриптам проекта Unity (имена классов и начало файла)
    static string ProjectContext(string full)
    {
        try
        {
            var dir = Path.GetDirectoryName(full)!;
            var sb = new StringBuilder();
            foreach (var f in Directory.GetFiles(dir, "*.cs"))
            {
                if (string.Equals(f, full, StringComparison.OrdinalIgnoreCase)) continue;
                if (Path.GetFileName(f) == "AkvinKit.cs") continue;
                var t = File.ReadAllText(f);
                sb.AppendLine("// " + Path.GetFileName(f) + "\n" + Cut(t, 1800));
                if (sb.Length > 6000) break;
            }
            return sb.ToString();
        }
        catch { return ""; }
    }

    // ---------- команды и программы ----------
    async Task<string> RunCmd(string cmd, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(cmd)) return "Пустая команда.";
        var blocked = Blocked(cmd);
        if (blocked != null) return "Отказ: " + blocked;
        if (!ReadOnlyCmd(cmd) && !Free && !await Allow("Выполнить команду PowerShell:\n" + cmd, true))
            return "Пользователь отклонил команду.";
        var (code, output) = await Sh.RunPs(cmd, Workspace, 120, ct);
        return $"Код выхода {code}\n{Cut(output, 5000)}";
    }

    async Task<string> Open(string target)
    {
        if (string.IsNullOrWhiteSpace(target)) return "Не указано, что открыть.";
        bool isUrl = Regex.IsMatch(target, @"^https?://", RegexOptions.IgnoreCase);
        bool bare = !isUrl && target.IndexOfAny(new[] { '\\', '/', ':' }) < 0 && !File.Exists(Resolve(target));
        var full = isUrl || bare ? target : Resolve(target);
        bool exe = bare || Regex.IsMatch(target, @"\.(exe|bat|cmd|ps1|msi|vbs|lnk|scr|jar|com)$", RegexOptions.IgnoreCase);
        bool inside = !isUrl && !bare && InWorkspace(full);
        bool ask = !(Free || (Auto && (isUrl || (inside && !exe))));
        if (ask && !await Allow("Открыть:\n" + full, true)) return "Пользователь отклонил.";
        try { Process.Start(new ProcessStartInfo(full) { UseShellExecute = true }); return "Открыто: " + full; }
        catch (Exception ex) { return "Не удалось открыть: " + ex.Message; }
    }

    async Task<string> WebSearch(string q)
    {
        if (string.IsNullOrWhiteSpace(q)) return "Пустой запрос.";
        var urls = await Web.Search(q, 4);
        if (urls.Count == 0) return "Ничего не нашла.";
        var sb = new StringBuilder();
        foreach (var u in urls)
        {
            try { sb.AppendLine($"[{u}]\n{Cut(await Web.Page(u), 1500)}\n"); }
            catch { sb.AppendLine($"[{u}] (не открылась)"); }
        }
        return sb.ToString();
    }

    // ---------- экран, мышь и клавиатура (Windows) ----------
    static string PsBlock(params string[] lines) => string.Join("\n", lines);

    async Task<string> ListWindows(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return "Только Windows.";
        var (_, o) = await Sh.RunPs("Get-Process | Where-Object {$_.MainWindowTitle} | Select-Object Id,ProcessName,MainWindowTitle | Format-Table -AutoSize | Out-String -Width 200", Workspace, 30, ct);
        return Cut(o, 3000);
    }

    async Task<bool> EnsureGui()
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (GuiAllowed) return true;
        if (!await Confirm("Разрешить Akvin управлять мышью и клавиатурой?\nКурсор начнёт двигаться сам. Чтобы мгновенно всё остановить, уведите мышь в ЛЕВЫЙ ВЕРХНИЙ угол экрана.")) return false;
        GuiAllowed = true;
        return true;
    }

    const string FailsafeLine = "$p0=[System.Windows.Forms.Cursor]::Position; if($p0.X -le 2 -and $p0.Y -le 2){'FAILSAFE';exit}";

    static void CheckFailsafe(string output)
    {
        if (output.Contains("FAILSAFE")) throw new OperationCanceledException("Мышь в левом верхнем углу: задача остановлена.");
    }

    async Task<string> Screenshot(string question, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return "Скриншоты работают только в Windows.";
        var path = Path.Combine(Path.GetTempPath(), "akvin_shot.png");
        var ps = PsBlock(
            "Add-Type -AssemblyName System.Windows.Forms,System.Drawing",
            "$b=[System.Windows.Forms.SystemInformation]::VirtualScreen",
            "$bmp=New-Object System.Drawing.Bitmap($b.Width,$b.Height)",
            "$g=[System.Drawing.Graphics]::FromImage($bmp)",
            "$g.CopyFromScreen($b.Left,$b.Top,0,0,$bmp.Size)",
            "$s=[Math]::Min(1.0,1280.0/[Math]::Max($b.Width,$b.Height))",
            "$nw=[int]($b.Width*$s);$nh=[int]($b.Height*$s)",
            "$small=New-Object System.Drawing.Bitmap($bmp,$nw,$nh)",
            $"$small.Save('{path}',[System.Drawing.Imaging.ImageFormat]::Png)",
            "\"$($b.Width) $($b.Height) $nw $nh $($b.Left) $($b.Top)\"");
        var (code, o) = await Sh.RunPs(ps, Workspace, 60, ct);
        var parts = o.Trim().Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 6 || !File.Exists(path)) return "Не удалось сделать скриншот: " + Cut(o, 400);
        int fw = int.Parse(parts[0]), nw = int.Parse(parts[2]), nh = int.Parse(parts[3]);
        scale = nw > 0 ? (double)fw / nw : 1;
        shotLeft = int.Parse(parts[4]); shotTop = int.Parse(parts[5]);
        var b64 = Convert.ToBase64String(await File.ReadAllBytesAsync(path, ct));
        try
        {
            var prompt = $"Это скриншот экрана размером {nw}x{nh} пикселей. {question}\nЕсли нужно указать место на экране, назови координаты центра в пикселях этого изображения (x,y). Отвечай по-русски, коротко и конкретно.";
            var ans = await Ollama.Vision(Model, prompt, b64, ct);
            return $"Скриншот {nw}x{nh}. {Cut(ans, 2500)}";
        }
        catch (Exception ex) { return "Модель не смогла посмотреть на картинку (нужна модель с поддержкой изображений, например gemma3): " + ex.Message; }
    }

    async Task<string> Click(int x, int y, string button, CancellationToken ct)
    {
        if (!await EnsureGui()) return "Управление мышью не разрешено.";
        int sx = (int)(x * scale) + shotLeft, sy = (int)(y * scale) + shotTop;
        string down = "2", up = "4";
        if (button.Equals("right", StringComparison.OrdinalIgnoreCase)) { down = "8"; up = "16"; }
        string click = $"[W.M]::mouse_event({down},0,0,0,[UIntPtr]::Zero);[W.M]::mouse_event({up},0,0,0,[UIntPtr]::Zero)";
        if (button.Equals("double", StringComparison.OrdinalIgnoreCase)) click = click + ";Start-Sleep -Milliseconds 80;" + click;
        var ps = PsBlock(
            "Add-Type -AssemblyName System.Windows.Forms,System.Drawing",
            "Add-Type -MemberDefinition '[DllImport(\"user32.dll\")] public static extern void mouse_event(uint f,uint dx,uint dy,uint d,UIntPtr e);' -Name M -Namespace W",
            FailsafeLine,
            $"[System.Windows.Forms.Cursor]::Position=New-Object System.Drawing.Point({sx},{sy})",
            "Start-Sleep -Milliseconds 150",
            click,
            "'ok'");
        var (_, o) = await Sh.RunPs(ps, Workspace, 30, ct);
        CheckFailsafe(o);
        return $"Клик в точке экрана ({sx},{sy}).";
    }

    async Task<string> TypeText(string text, CancellationToken ct)
    {
        if (!await EnsureGui()) return "Управление клавиатурой не разрешено.";
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        var ps = PsBlock(
            "Add-Type -AssemblyName System.Windows.Forms",
            FailsafeLine,
            $"$t=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{b64}'))",
            "Set-Clipboard -Value $t",
            "Start-Sleep -Milliseconds 120",
            "[System.Windows.Forms.SendKeys]::SendWait('^v')",
            "'ok'");
        var (_, o) = await Sh.RunPs(ps, Workspace, 30, ct);
        CheckFailsafe(o);
        return "Текст введён (" + text.Length + " символов).";
    }

    async Task<string> PressKeys(string keys, CancellationToken ct)
    {
        if (!await EnsureGui()) return "Управление клавиатурой не разрешено.";
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(keys));
        var ps = PsBlock(
            "Add-Type -AssemblyName System.Windows.Forms",
            FailsafeLine,
            $"$k=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{b64}'))",
            "[System.Windows.Forms.SendKeys]::SendWait($k)",
            "'ok'");
        var (_, o) = await Sh.RunPs(ps, Workspace, 30, ct);
        CheckFailsafe(o);
        return "Нажато: " + keys;
    }

    async Task<string> FocusWindow(string title, CancellationToken ct)
    {
        if (!await EnsureGui()) return "Управление окнами не разрешено.";
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(title));
        var ps = PsBlock(
            $"$t=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{b64}'))",
            "$ok=(New-Object -ComObject WScript.Shell).AppActivate($t)",
            "\"$ok\"");
        var (_, o) = await Sh.RunPs(ps, Workspace, 20, ct);
        return o.Trim().StartsWith("True") ? "Окно активировано." : "Окно с таким названием не найдено.";
    }

    // ---------- Unity ----------
    string UnityStatus()
    {
        var eds = UnityKit.FindEditors();
        var sb = new StringBuilder();
        sb.AppendLine(eds.Count == 0
            ? "Редактор Unity не найден. Проект всё равно можно создать; пользователю нужно установить Unity через Unity Hub (бесплатная лицензия Personal) и открыть проект."
            : "Найдены редакторы Unity: " + string.Join(", ", eds.Select(e => e.Version + " (" + e.Exe + ")")));
        try
        {
            var projects = Directory.GetDirectories(Workspace)
                .Where(d => Directory.Exists(Path.Combine(d, "Assets"))).Select(d => Path.GetFileName(d)).ToList();
            sb.AppendLine("Проекты в рабочей папке: " + (projects.Count == 0 ? "нет" : string.Join(", ", projects)));
        }
        catch { }
        return sb.ToString();
    }

    string? ProjectPath(string p, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(p)) { error = "Не указан проект."; return null; }
        var full = Resolve(p);
        if (!Directory.Exists(Path.Combine(full, "Assets"))) { error = "Это не проект Unity (нет папки Assets): " + full; return null; }
        if (!InWorkspace(full)) { error = "Проект должен лежать в рабочей папке: " + Workspace; return null; }
        return full;
    }

    async Task<string> UnityNew(string name, string template)
    {
        var ed = UnityKit.Pick();
        if (!await Allow($"Создать проект Unity «{name}» (шаблон {template}) в папке:\n{Workspace}", !Auto)) return "Пользователь отклонил.";
        Directory.CreateDirectory(Workspace);
        var dir = UnityKit.CreateProject(Workspace, name, template, ed?.Version ?? "");
        var files = Directory.GetFiles(Path.Combine(dir, "Assets", "Scripts")).Select(f => "Assets/Scripts/" + Path.GetFileName(f));
        return $"Проект создан: {dir}\nШаблон: {template}. Скрипты: {string.Join(", ", files)}\nUnity: {(ed == null ? "не найден (пользователь откроет проект позже)" : ed.Version)}.\nИмя проекта для следующих инструментов: {Path.GetFileName(dir)}";
    }

    async Task<string> UnityCompile(string project, CancellationToken ct)
    {
        var path = ProjectPath(project, out var err);
        if (path == null) return err;
        var ed = UnityKit.Pick();
        if (ed == null) return "Unity не найден, проверить компиляцию нельзя. Скажи об этом пользователю в final.";
        if (!await Allow("Запустить Unity в фоне для проверки кода проекта:\n" + path, !Auto)) return "Пользователь отклонил.";
        return await UnityKit.Compile(path, ed.Exe, ct, Log);
    }

    async Task<string> UnityBuild(string project, CancellationToken ct)
    {
        var path = ProjectPath(project, out var err);
        if (path == null) return err;
        var ed = UnityKit.Pick();
        if (ed == null) return "Unity не найден, собрать игру нельзя.";
        if (!await Allow("Собрать игру в exe через Unity:\n" + path, !Auto)) return "Пользователь отклонил.";
        return await UnityKit.Build(path, ed.Exe, ct, Log);
    }

    async Task<string> UnityOpen(string project)
    {
        var path = ProjectPath(project, out var err);
        if (path == null) return err;
        var ed = UnityKit.Pick();
        if (ed == null) return "Unity не найден. Пользователь может добавить проект в Unity Hub: " + path;
        if (!Free && !await Allow("Открыть проект в редакторе Unity:\n" + path, true)) return "Пользователь отклонил.";
        Process.Start(new ProcessStartInfo(ed.Exe, $"-projectPath \"{path}\"") { UseShellExecute = true });
        return "Unity запущен с проектом " + path;
    }

    async Task<string> UnityRun(string project)
    {
        var path = ProjectPath(project, out var err);
        if (path == null) return err;
        var exe = Path.Combine(path, "Build", "Game.exe");
        if (!File.Exists(exe)) return "Игра ещё не собрана (нет Build/Game.exe). Вызови unity_build.";
        if (!Auto && !await Allow("Запустить игру:\n" + exe, true)) return "Пользователь отклонил.";
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
        return "Игра запущена: " + exe;
    }
}
