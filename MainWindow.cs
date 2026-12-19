using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;

class MainWindow : Window
{
    readonly ComboBox models = new() { MinWidth = 180 };
    readonly CheckBox web = new() { Content = "Интернет", IsChecked = true };
    readonly TextBox topics = new() { Watermark = "Темы для самообучения через запятую", MinWidth = 200 };
    readonly Button learnBtn = new() { Content = "Учиться сейчас" };
    readonly SelectableTextBlock chat = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(12) };
    readonly ScrollViewer scroll;
    readonly TextBox input = new() { Watermark = "Напишите сообщение и нажмите Enter" };
    readonly Button send = new() { Content = "Отправить" };
    readonly TextBlock status = new() { Margin = new Thickness(10, 2), Opacity = 0.7 };
    readonly List<(string role, string content)> history = new();
    readonly Button agentBtn = new() { Content = "Агент (ПК и Unity)" };
    readonly Button mcBtn = new() { Content = "Minecraft (меню)" };
    readonly CheckBox deep = new() { Content = "Глубокое мышление" };
    readonly Button lifeBtn = new() { Content = "Симуляция жизни" };
    readonly Button copyBtn = new() { Content = "Копировать код", IsEnabled = false };
    List<string> installed = new();
    string lastCode = "";
    bool busy, learning;

    public MainWindow()
    {
        Title = Persona.Name;
        Width = 1500;
        Height = 700;
        scroll = new ScrollViewer { Content = chat };

        var top = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(8) };
        top.Children.Add(models); top.Children.Add(web); top.Children.Add(topics); top.Children.Add(learnBtn); top.Children.Add(copyBtn); top.Children.Add(lifeBtn); top.Children.Add(deep); top.Children.Add(mcBtn); top.Children.Add(agentBtn);

        var bottom = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(8) };
        input.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(send, 1);
        bottom.Children.Add(input); bottom.Children.Add(send);

        var foot = new StackPanel();
        foot.Children.Add(status); foot.Children.Add(bottom);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(foot); root.Children.Add(scroll);
        Content = root;

        topics.Text = Store.Cfg.Topics;
        send.Click += async (_, _) => await Send();
        input.KeyDown += async (_, e) => { if (e.Key == Key.Enter) await Send(); };
        learnBtn.Click += async (_, _) => await LearnTopics();
        lifeBtn.Click += (_, _) => new LifeWindow(models.SelectedItem as string ?? "").Show(this);
        mcBtn.Click += (_, _) => new MinecraftWindow { Model = models.SelectedItem as string ?? "" }.Show(this);
        agentBtn.Click += (_, _) => new AgentWindow(models.SelectedItem as string ?? "", installed).Show(this);
        copyBtn.Click += async (_, _) =>
        {
            if (lastCode.Length == 0 || Clipboard == null) return;
            await Clipboard.SetTextAsync(lastCode);
            status.Text = "Код скопирован в буфер обмена.";
        };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(60) };
        timer.Tick += async (_, _) => await LearnTopics();
        timer.Start();

        Opened += async (_, _) => await LoadModels();
        Closing += (_, _) =>
        {
            Store.Cfg.Topics = topics.Text ?? "";
            Store.Cfg.Model = models.SelectedItem as string ?? "";
            Store.Save();
        };
    }

    static readonly Regex CodeRe = new(
        @"(\bкод\w*|напиши\s+(?:мне\s+)?(?:программу|скрипт|функцию|класс|бота|игру|сайт|приложение)|\bскрипт\w*|функци[юя]|программ[ауы]|\bpython\b|\bпитон\w*|\bc#|\bjavascript\b|\bjs\b|\bhtml\b|\bcss\b|\bsql\b|\bjava\b|\bbug\b|\bбаг\w*|\bdebug\b|рефактор)",
        RegexOptions.IgnoreCase);

    static string Ext(string lang) => lang.ToLowerInvariant() switch
    {
        "python" or "py" => "py",
        "csharp" or "cs" or "c#" => "cs",
        "javascript" or "js" => "js",
        "typescript" or "ts" => "ts",
        "html" => "html",
        "css" => "css",
        "bash" or "sh" or "shell" => "sh",
        "bat" or "batch" or "cmd" => "bat",
        "powershell" or "ps1" => "ps1",
        "java" => "java",
        "cpp" or "c++" => "cpp",
        "c" => "c",
        "rust" or "rs" => "rs",
        "go" => "go",
        "json" => "json",
        "sql" => "sql",
        "kotlin" => "kt",
        "php" => "php",
        _ => "txt"
    };

    // Находит блоки кода в ответе, сохраняет их в файлы и запоминает последний для кнопки «Копировать код»
    void SaveCode(string answer)
    {
        var ms = Regex.Matches(answer, "```([\\w+#-]*)[ \\t]*\\r?\\n(.*?)```", RegexOptions.Singleline);
        if (ms.Count == 0) return;
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Akvin", "code");
            Directory.CreateDirectory(dir);
            var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            int i = 0;
            foreach (Match m in ms)
            {
                i++;
                var code = m.Groups[2].Value.TrimEnd();
                lastCode = code;
                if (!code.Contains('\n')) continue;
                var file = Path.Combine(dir, $"akvin_{stamp}_{i}.{Ext(m.Groups[1].Value)}");
                File.WriteAllText(file, code);
                Say($"Код сохранён: {file}\n");
            }
            Say("\n");
            copyBtn.IsEnabled = lastCode.Length > 0;
        }
        catch (Exception ex) { Say($"[Не удалось сохранить код: {ex.Message}]\n\n"); }
    }

    static readonly Regex ImgCmd = new(@"^\s*(?:/img|/фото)\b\s*(?<d>.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
    const string ImgNoun = @"\b(?:картинк\w*|фото\w*|изображени\w*|рисун\w*|иллюстраци\w*|арт\w*|image|picture|photo)\b";

    // Понимает «нарисуй ...», «сделай картинку ...», «сгенерируй фото ...», «создай изображение ...», «/img ...»
    static bool IsImage(string q, out string desc)
    {
        desc = "";
        var m = ImgCmd.Match(q);
        if (m.Success) { desc = m.Groups["d"].Value.Trim(); return true; }

        bool draw = Regex.IsMatch(q, @"\b(?:нарис\w*|draw)\b", RegexOptions.IgnoreCase);
        bool make = Regex.IsMatch(q, @"\b(?:сгенерир\w*|создай|создать|сделай|сделать|покажи|generate|make)\b", RegexOptions.IgnoreCase)
                    && Regex.IsMatch(q, ImgNoun, RegexOptions.IgnoreCase)
                    && !Regex.IsMatch(q, @"^\s*(?:как|почему|зачем|что такое|how|why)\b", RegexOptions.IgnoreCase);
        if (!draw && !make) return false;

        desc = Regex.Replace(q, @"\b(?:нарис\w*|сгенерир\w*|создай|создать|сделай|сделать|покажи|мне|пожалуйста|generate|draw|make)\b", " ", RegexOptions.IgnoreCase);
        desc = Regex.Replace(desc, ImgNoun, " ", RegexOptions.IgnoreCase);
        desc = Regex.Replace(desc, @"\s+", " ").Trim(' ', ':', ',', '-', '.');
        return true;
    }

    static string Tail(string s) => s.Length > 500 ? s[^500..] : s;

    async Task MakeImage(string model, string desc)
    {
        if (desc.Length == 0)
        {
            Say($"{Persona.Name}: Что нарисовать? Например: нарисуй кота в космосе.\n\n");
            return;
        }
        var why = ImageGen.NotReady();
        if (why != null)
        {
            Say($"{Persona.Name}: Рисование ещё не настроено. {why}\nЗапустите setup_images.bat (он скачает всё нужное), потом попробуйте снова.\n\n");
            return;
        }

        // Генераторы картинок лучше понимают английский, поэтому просим модель перевести описание
        var en = desc;
        status.Text = "Придумываю описание для рисунка...";
        try
        {
            var msgs = new List<(string role, string content)>
            {
                ("system", "Translate the user's image description into one concise, vivid English prompt for an image generator. Output only the prompt, without quotes or explanations."),
                ("user", desc)
            };
            var sb = "";
            await foreach (var t in Ollama.Chat(model, msgs)) sb += t;
            sb = sb.Trim();
            if (sb.Length > 0) en = sb;
        }
        catch { }

        Say($"{Persona.Name}: Рисую... (описание: {en})\n");
        status.Text = "Рисую, это займёт от нескольких секунд до пары минут...";
        var (path, log) = await ImageGen.Run(en);
        if (path == null)
        {
            Say($"Не получилось нарисовать.\n{Tail(log)}\n\n");
            return;
        }
        Say($"Готово! Файл сохранён: {path}\n\n");
        ShowImage(path);
    }

    void ShowImage(string path)
    {
        try
        {
            var w = new Window
            {
                Title = Persona.Name + " - " + Path.GetFileName(path),
                Width = 720,
                Height = 740,
                Content = new Image
                {
                    Source = new Avalonia.Media.Imaging.Bitmap(path),
                    Stretch = Avalonia.Media.Stretch.Uniform
                }
            };
            w.Show(this);
        }
        catch
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
    }

    void Say(string s) { chat.Text += s; scroll.ScrollToEnd(); }

    async Task LoadModels()
    {
        try
        {
            var list = await Ollama.Models();
            list.RemoveAll(m => m.StartsWith(Ollama.EmbedModel));
            installed = list;
            models.ItemsSource = list;
            models.SelectedItem = list.FirstOrDefault(m => m.StartsWith("akvin")) ?? (list.Contains(Store.Cfg.Model) ? Store.Cfg.Model : list.FirstOrDefault());
            if (list.Count == 0)
                Say("Нет моделей. В терминале выполните: ollama pull gemma3:4b\n\n");
            status.Text = $"Ollama подключена. Знаний в памяти: {Store.Items.Count}";
        }
        catch
        {
            Say("Ollama не запущена. Установите её с ollama.com, запустите и перезапустите приложение.\n\n");
        }
    }

    async Task Send()
    {
        var q = input.Text?.Trim();
        if (busy || string.IsNullOrEmpty(q)) return;
        if (models.SelectedItem is not string model) { Say("Сначала выберите модель.\n\n"); return; }

        busy = true;
        input.Text = "";
        Say($"Вы: {q}\n\n");
        try
        {
            if (q.StartsWith("запомни", StringComparison.OrdinalIgnoreCase))
            {
                await Store.Add(q, "пользователь");
                Store.Save();
                Say($"{Persona.Name}: Запомнил.\n\n");
                return;
            }

            if (IsImage(q, out var imgDesc))
            {
                await MakeImage(model, imgDesc);
                status.Text = $"Знаний в памяти: {Store.Items.Count}";
                return;
            }

            var isCode = CodeRe.IsMatch(q);
            var useModel = model;
            if (isCode)
            {
                var cm = installed.FirstOrDefault(m => m.Contains("coder"));
                if (cm != null) useModel = cm;
            }
            var ctx = await Brain.BuildContext(q, web.IsChecked == true && !isCode, s => status.Text = s);
            var plan = "";
            if (deep.IsChecked == true)
            {
                status.Text = "Думаю глубже...";
                try
                {
                    plan = await Ollama.Ask(useModel,
                        "Ты внимательный аналитик. Кратко и по шагам разбери вопрос пользователя на русском: что именно спрашивают, какие факты и расчёты нужны, возможные ловушки, и набросай черновик ответа. Если дан контекст, опирайся на него. Не пиши лишнего.",
                        "Вопрос: " + q + (ctx.Length > 0 ? "\n\nКонтекст:\n" + ctx : ""));
                }
                catch { }
            }
            var sys = Persona.Prompt + "\nСегодня: " + DateTime.Now.ToString("dd.MM.yyyy HH:mm") + ".\n\n" + ctx
                      + (plan.Length > 0 ? "\n\nТвои черновые рассуждения (не показывай их, используй чтобы ответить точнее и исправить ошибки): " + plan : "")
                      + "\n\n" + Persona.Reminder;

            var msgs = new List<(string role, string content)> { ("system", sys) };
            msgs.AddRange(history.TakeLast(20));
            msgs.Add(("user", q));

            status.Text = isCode ? $"Пишу код ({useModel})..." : "Думаю...";
            Say($"{Persona.Name}: ");
            var answer = "";
            await foreach (var t in Ollama.Chat(useModel, msgs)) { answer += t; Say(t); }
            Say("\n\n");
            SaveCode(answer);

            history.Add(("user", q));
            history.Add(("assistant", answer));
            status.Text = $"Знаний в памяти: {Store.Items.Count}";
        }
        catch (Exception ex) { Say($"\n[Ошибка: {ex.Message}]\n\n"); }
        finally { busy = false; }
    }

    async Task LearnTopics()
    {
        if (learning) return;
        learning = true;
        try
        {
            var list = (topics.Text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            int found = 0;
            foreach (var t in list)
            {
                status.Text = $"Учусь: {t}...";
                found += (await Brain.Learn(t, 1)).Count;
            }
            status.Text = found == 0
                ? "Ничего не нашла: нет интернета, поиск заблокирован или не заданы темы."
                : $"Готово. Прочитано фрагментов: {found}. Знаний в памяти: {Store.Items.Count}";
        }
        catch (Exception ex) { status.Text = "Ошибка обучения: " + ex.Message; }
        finally { learning = false; }
    }
}
