using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// Цикл агента: план -> шаг (JSON с инструментом) -> результат -> ... -> итог -> самопроверка
class AgentRunner
{
    readonly AgentTools tools;
    readonly string model;
    public Action<string> Log = _ => { };
    public int MaxSteps = 40;

    public AgentRunner(AgentTools tools, string model) { this.tools = tools; this.model = model; }

    const string Prompt = """
Ты Akvin, ИИ-агент на компьютере пользователя (Windows). Ты решаешь задачу по шагам, вызывая инструменты. Думай внимательно и проверяй результат каждого шага.

ФОРМАТ ОТВЕТА: на каждом шаге ровно ОДИН JSON-объект, без текста вокруг:
{"thought":"что делаю и зачем (1-2 фразы)","tool":"имя_инструмента","args":{...}}
Когда задача полностью выполнена (или невозможна), верни:
{"final":"итог для пользователя: что сделано, где лежат файлы, как запустить"}

ИНСТРУМЕНТЫ (args в фигурных скобках):
list_dir {path} | read_file {path} | write_file {path,content} (короткие файлы) | write_code {path,spec} | make_dir {path} | delete {path}
  write_code: КОД И СКРИПТЫ пишет специальная модель по твоему описанию spec. Чтобы исправить ошибку, опиши её в spec, текущий код файла подставится сам.
run_cmd {command} (PowerShell) | open {target} (сайт, файл или программа) | web_search {query} | web_fetch {url} | list_windows {}
screenshot {question} (посмотреть на экран и ответить на вопрос) | click {x,y,button} (координаты как на последнем скриншоте; button: left, right, double) | type_text {text} | press_keys {keys} (синтаксис SendKeys: ^s = Ctrl+S, {ENTER}) | focus_window {title}
unity_status {} | unity_new_project {name,template} (template: shooter, platformer, collector, empty) | unity_compile {project} | unity_build {project} | unity_open {project} | unity_run {project}
ask_user {question} (только если без ответа никак)

ПРАВИЛА:
- Рабочая папка: {WS}. Относительные пути считаются от неё.
- Сначала посмотри, что есть (list_dir, unity_status), потом действуй. Не выдумывай файлы, пути и результаты.
- Игры на Unity: создай проект через unity_new_project (шаблон выбери по смыслу задачи), доработай игру через write_code (меняй и добавляй файлы в Assets/Scripts), потом вызови unity_compile. Если есть ошибки, исправь их через write_code и повтори (до 5 раз). Потом unity_build, и в final назови путь к Build/Game.exe. В проекте нет внешних пакетов: только UnityEngine, старый Input, интерфейс через OnGUI.
- Если Unity не найден, всё равно создай проект и в final объясни, как открыть его в Unity Hub.
- Если инструмент вернул ошибку или отказ, не повторяй то же самое: измени подход или объясни в final.
- Один инструмент за шаг. thought краткий.
Сегодня: {DATE}. Система: {OS}. Unity: {UNITY}.
""";

    string SystemPrompt()
    {
        var eds = UnityKit.FindEditors();
        return Prompt
            .Replace("{WS}", tools.Workspace)
            .Replace("{DATE}", DateTime.Now.ToString("dd.MM.yyyy HH:mm"))
            .Replace("{OS}", Environment.OSVersion.VersionString)
            .Replace("{UNITY}", eds.Count > 0 ? string.Join(", ", eds.Select(e => e.Version)) : "не найден");
    }

    static bool TryParse(string s, out JsonElement root)
    {
        root = default;
        s = Regex.Replace(s.Trim(), @"^```(?:json)?\s*|\s*```$", "", RegexOptions.IgnoreCase);
        int a = s.IndexOf('{'), b = s.LastIndexOf('}');
        if (a < 0 || b <= a) return false;
        try
        {
            using var d = JsonDocument.Parse(s.Substring(a, b - a + 1));
            root = d.RootElement.Clone();
            return root.ValueKind == JsonValueKind.Object;
        }
        catch { return false; }
    }

    static string Get(JsonElement r, string k) =>
        r.TryGetProperty(k, out var v) ? (v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString()) : "";

    static string Short(string s, int n) => s.Length <= n ? s : s.Substring(0, n) + "...";

    static List<(string role, string content)> Trim(List<(string role, string content)> m)
    {
        if (m.Count <= 18 || m.Sum(x => x.content.Length) <= 28000) return m;
        var o = new List<(string role, string content)> { m[0], m[1], ("user", "(более ранние шаги скрыты для экономии памяти; опирайся на последние результаты)") };
        o.AddRange(m.Skip(m.Count - 14));
        return o;
    }

    public async Task<string> Run(string task, CancellationToken ct)
    {
        var msgs = new List<(string role, string content)> { ("system", SystemPrompt()), ("user", "Задача: " + task) };

        // 1. Сначала план: так модель меньше «мечется»
        try
        {
            var plan = await Ollama.Complete(model, new List<(string role, string content)>
            {
                ("system", "Ты планировщик. Составь короткий пошаговый план (3-8 пунктов, по одному предложению) для выполнения задачи на компьютере пользователя. Если это игра на Unity, включи шаги: создать проект из шаблона, доработать код, проверить компиляцию, собрать exe. Отвечай только списком."),
                ("user", task)
            }, temp: 0.3, ct: ct);
            Log("План:\n" + plan);
            msgs[1] = ("user", "Задача: " + task + "\n\nПлан (можно менять по ходу дела):\n" + plan);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { return "Не удалось связаться с моделью (запущена ли Ollama?): " + ex.Message; }

        int badJson = 0, reviews = 0;
        var recent = new List<string>();
        for (int step = 1; step <= MaxSteps; step++)
        {
            ct.ThrowIfCancellationRequested();
            string reply;
            try { reply = await Ollama.Complete(model, Trim(msgs), json: true, numCtx: 12288, temp: 0.3, ct: ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { return "Ошибка модели: " + ex.Message; }

            if (!TryParse(reply, out var root))
            {
                if (++badJson > 5) return "Модель не смогла ответить в нужном формате. Попробуйте модель побольше (setup_smarter.bat).";
                msgs.Add(("assistant", reply));
                msgs.Add(("user", "Это не JSON. Ответь ОДНИМ JSON-объектом по формату из инструкции."));
                continue;
            }

            if (root.TryGetProperty("final", out var fin))
            {
                var finalText = fin.ValueKind == JsonValueKind.String ? fin.GetString() ?? "" : fin.ToString();
                if (reviews < 2 && step > 2)
                {
                    reviews++;
                    var (ok, missing) = await Review(task, msgs, finalText, ct);
                    if (!ok)
                    {
                        Log("Самопроверка: не всё готово. " + missing);
                        msgs.Add(("assistant", reply));
                        msgs.Add(("user", "Проверка показала, что задача выполнена не полностью: " + missing + ". Продолжай работу, вызывай инструменты."));
                        continue;
                    }
                }
                return finalText;
            }

            var tool = Get(root, "tool");
            var thought = Get(root, "thought");
            JsonElement args = root.TryGetProperty("args", out var ar) && ar.ValueKind == JsonValueKind.Object ? ar : default;
            var argText = args.ValueKind == JsonValueKind.Object ? Short(args.ToString(), 300) : "";
            Log($"Шаг {step}: {thought}");
            Log($"  -> {tool} {argText}");

            // защита от зацикливания
            var sig = tool + argText;
            recent.Add(sig);
            if (recent.Count > 6) recent.RemoveAt(0);
            bool loop = recent.Count(x => x == sig) >= 3;

            string obs;
            try { obs = await tools.Execute(tool, args, ct); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { obs = "ОШИБКА: " + ex.Message; }
            Log("  <- " + Short(obs.Replace("\r", "").Replace("\n", " | "), 400));

            msgs.Add(("assistant", reply));
            msgs.Add(("user", "Результат " + tool + ":\n" + Short(obs, 4000) +
                (loop ? "\n\nВНИМАНИЕ: ты повторяешь одно и то же. Измени подход или заверши задачу и объясни проблему." : "")));
        }
        return "Остановлено: достигнут лимит шагов (" + MaxSteps + "). Можно запустить задачу ещё раз, продолжив с того места.";
    }

    // Отдельная проверка результата: выполнена ли задача на самом деле
    async Task<(bool ok, string missing)> Review(string task, List<(string role, string content)> msgs, string finalText, CancellationToken ct)
    {
        try
        {
            var hist = new StringBuilder();
            foreach (var m in msgs.Skip(2)) if (m.role == "user") hist.AppendLine(Short(m.content.Replace("\n", " "), 500));
            var r = await Ollama.Complete(model, new List<(string role, string content)>
            {
                ("system", "Ты строгий проверяющий. По результатам работы инструментов определи, выполнена ли задача пользователя ПОЛНОСТЬЮ. Ответь JSON: {\"ok\":true или false,\"missing\":\"чего не хватает\"}. ok=true только если по результатам видно, что итог достигнут (например, для Unity: компиляция прошла без ошибок)."),
                ("user", $"Задача: {task}\n\nРезультаты шагов:\n{Short(hist.ToString(), 6000)}\n\nИтог агента: {finalText}")
            }, json: true, temp: 0.1, ct: ct);
            if (TryParse(r, out var j))
            {
                bool ok = j.TryGetProperty("ok", out var o) && (o.ValueKind == JsonValueKind.True || o.ToString().Equals("true", StringComparison.OrdinalIgnoreCase));
                return (ok, Get(j, "missing"));
            }
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        return (true, "");
    }
}
