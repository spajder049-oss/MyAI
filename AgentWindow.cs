using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using System.Diagnostics;

// Окно агента: Akvin выполняет задачи на компьютере и делает игры на Unity. Опасное только с вашего разрешения.
class AgentWindow : Window
{
    readonly string model, coder;
    readonly TextBox taskBox = new()
    {
        AcceptsReturn = true,
        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        MinHeight = 80,
        Watermark = "Что нужно сделать? Например: сделай на Unity игру про космический шутер, проверь код и собери exe"
    };
    readonly Button runBtn = new() { Content = "Выполнить" };
    readonly Button stopBtn = new() { Content = "Стоп", IsEnabled = false };
    readonly ComboBox modeBox = new()
    {
        ItemsSource = new[]
        {
            "Спрашивать разрешение на каждое действие (самый безопасный)",
            "Безопасное само, остальное спросить (проекты и Unity в рабочей папке)",
            "Свободно (спрошу только про удаление; опасное всё равно запрещено)"
        },
        SelectedIndex = 0,
        MinWidth = 440
    };
    readonly TextBox wsBox = new() { MinWidth = 440 };
    readonly Button openWs = new() { Content = "Открыть папку" };
    readonly TextBox unityBox = new() { Watermark = "Путь к Unity.exe (если сам не найдётся)", MinWidth = 440 };
    readonly Button unityBtn = new() { Content = "Проверить Unity" };
    readonly SelectableTextBlock log = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(10) };
    readonly ScrollViewer scroll;
    readonly TextBlock status = new() { Margin = new Thickness(10, 4), Opacity = 0.7 };
    AgentTools? cur;
    CancellationTokenSource? cts;
    bool running;
    string wsPath = "";

    static T M<T>(T c) where T : Control { c.Margin = new Thickness(0, 0, 8, 6); return c; }
    static TextBlock L2(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };

    public AgentWindow(string model, List<string> installed)
    {
        this.model = model;
        coder = installed.FirstOrDefault(m => m.Contains("coder")) ?? model;
        Title = "Akvin: агент (компьютер и игры на Unity)";
        Width = 1000;
        Height = 820;
        scroll = new ScrollViewer { Content = log };
        wsBox.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Akvin", "workspace");

        var presets = new WrapPanel();
        void Preset(string title, string text)
        {
            var b = new Button { Content = title };
            b.Click += (_, _) => taskBox.Text = text;
            presets.Children.Add(M(b));
        }
        Preset("Игра: космический шутер",
            "Сделай на Unity игру «космический шутер» на основе шаблона shooter: добавь волны врагов, которые становятся быстрее, бонусные жизни и сохранение рекорда. Проверь компиляцию, исправь ошибки и собери exe.");
        Preset("Игра: платформер",
            "Сделай на Unity платформер на основе шаблона platformer: добавь больше платформ и монет, движущиеся платформы и экран победы. Проверь компиляцию, исправь ошибки и собери exe.");
        Preset("Игра: 3D-сбор кубов",
            "Сделай на Unity 3D-игру на основе шаблона collector: добавь бонусы скорости и разные уровни сложности. Проверь компиляцию, исправь ошибки и собери exe.");
        Preset("Своя игра по идее",
            "Придумай и сделай на Unity простую игру по моей идее: (ОПИШИТЕ ИДЕЮ ЗДЕСЬ). Выбери подходящий шаблон, доработай код, проверь компиляцию, исправь ошибки и собери exe.");
        Preset("Что на экране",
            "Сделай скриншот и опиши, что сейчас открыто на экране.");
        Preset("Разобрать Рабочий стол (только анализ)",
            "Посмотри папку «" + Environment.GetFolderPath(Environment.SpecialFolder.Desktop) + "», скажи, какие файлы там лежат, и предложи, как разложить их по папкам. Ничего не перемещай и не удаляй.");

        var runRow = new WrapPanel();
        runRow.Children.Add(M(runBtn)); runRow.Children.Add(M(stopBtn));
        var modeRow = new WrapPanel();
        modeRow.Children.Add(L2("Режим:")); modeRow.Children.Add(M(modeBox));
        var wsRow = new WrapPanel();
        wsRow.Children.Add(L2("Рабочая папка:")); wsRow.Children.Add(M(wsBox)); wsRow.Children.Add(M(openWs));
        var unityRow = new WrapPanel();
        unityRow.Children.Add(L2("Unity:")); unityRow.Children.Add(M(unityBox)); unityRow.Children.Add(M(unityBtn));

        var top = new StackPanel { Margin = new Thickness(8) };
        top.Children.Add(M(taskBox)); top.Children.Add(presets); top.Children.Add(runRow);
        top.Children.Add(modeRow); top.Children.Add(wsRow); top.Children.Add(unityRow);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(status); root.Children.Add(scroll);
        Content = root;

        log.Text =
            "Агент выполняет задачу шагами: составляет план, пользуется инструментами (файлы, команды, интернет, экран, мышь и клавиатура, Unity) и сам проверяет результат.\n" +
            "• Игры на Unity: нужен установленный Unity (через Unity Hub, бесплатная лицензия Personal). Akvin создаст проект, напишет код, проверит компиляцию, исправит ошибки и соберёт Game.exe.\n" +
            "• Опасное (удаление, команды, запуск программ, управление мышью) только с вашего разрешения. Остановить в любой момент: кнопка «Стоп» или мышь в левый верхний угол экрана.\n" +
            "• Код пишет модель для программирования (setup_coder.bat), планирует основная модель. Чем модель больше (setup_smarter.bat), тем лучше результат.\n\n" +
            $"Основная модель: {(model.Length > 0 ? model : "не выбрана")}; для кода: {coder}.\n\n";

        runBtn.Click += async (_, _) => await RunTask();
        stopBtn.Click += (_, _) => { try { cts?.Cancel(); } catch { } };
        openWs.Click += (_, _) =>
        {
            try { Directory.CreateDirectory(wsBox.Text ?? ""); Process.Start(new ProcessStartInfo(wsBox.Text ?? "") { UseShellExecute = true }); } catch { }
        };
        unityBtn.Click += (_, _) => CheckUnity();
        Opened += (_, _) => CheckUnity();
    }

    void CheckUnity()
    {
        UnityKit.CustomEditor = (unityBox.Text ?? "").Trim();
        var eds = UnityKit.FindEditors();
        L(eds.Count == 0
            ? "Unity не найден. Установите Unity Hub и редактор (unity.com/download), войдите в аккаунт и активируйте бесплатную лицензию Personal. Либо укажите путь к Unity.exe выше. Без Unity проект игры всё равно создаётся."
            : "Найден Unity: " + string.Join(", ", eds.Select(e => e.Version)) + ". Если при проверке кода Unity скажет про лицензию, откройте Unity Hub и активируйте её.");
    }

    void L(string s)
    {
        log.Text += s + "\n";
        scroll.ScrollToEnd();
        try
        {
            if (wsPath.Length > 0) File.AppendAllText(Path.Combine(wsPath, "agent.log"), DateTime.Now.ToString("HH:mm:ss ") + s + "\n");
        }
        catch { }
    }

    async Task RunTask()
    {
        if (running) return;
        var task = (taskBox.Text ?? "").Trim();
        if (task.Length == 0) return;
        if (model.Length == 0) { L("Сначала выберите модель в главном окне и запустите Ollama."); return; }
        try
        {
            wsPath = Path.GetFullPath((wsBox.Text ?? "").Trim());
            Directory.CreateDirectory(wsPath);
        }
        catch (Exception ex) { L("Неверная рабочая папка: " + ex.Message); return; }

        UnityKit.CustomEditor = (unityBox.Text ?? "").Trim();
        running = true;
        cts = new CancellationTokenSource();
        runBtn.IsEnabled = false; stopBtn.IsEnabled = true;
        status.Text = "Akvin работает...";
        cur = new AgentTools
        {
            Workspace = wsPath,
            Mode = (Autonomy)modeBox.SelectedIndex,
            Model = model,
            CoderModel = coder,
            Confirm = ConfirmDialog,
            AskUser = AskDialog,
            Log = L
        };
        L($"\n=== Задача: {task}");
        try
        {
            var result = await new AgentRunner(cur, model) { Log = L }.Run(task, cts.Token);
            L("\n=== ИТОГ ===\n" + result);
        }
        catch (OperationCanceledException ex) { L("\nОстановлено. " + ex.Message); }
        catch (Exception ex) { L("\n[Ошибка] " + ex.Message); }
        finally
        {
            running = false;
            runBtn.IsEnabled = true; stopBtn.IsEnabled = false;
            status.Text = "";
        }
    }

    async Task<bool> ConfirmDialog(string text)
    {
        var dlg = new Window
        {
            Title = "Akvin просит разрешения",
            Width = 580,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            CanResize = false
        };
        var msg = new SelectableTextBlock { Text = text, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(16) };
        var allow = new Button { Content = "Разрешить" };
        var deny = new Button { Content = "Отклонить" };
        var all = new Button { Content = "Разрешить всё до конца задачи" };
        allow.Click += (_, _) => dlg.Close(1);
        deny.Click += (_, _) => dlg.Close(0);
        all.Click += (_, _) => dlg.Close(2);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(16, 0, 16, 16) };
        row.Children.Add(allow); row.Children.Add(deny); row.Children.Add(all);
        var box = new StackPanel();
        box.Children.Add(msg); box.Children.Add(row);
        dlg.Content = box;
        var r = await dlg.ShowDialog<int>(this);
        if (r == 2 && cur != null) cur.AllowAll = true;
        return r >= 1;
    }

    async Task<string> AskDialog(string question)
    {
        var dlg = new Window
        {
            Title = "Akvin спрашивает",
            Width = 560,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var q = new SelectableTextBlock { Text = question, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(16, 16, 16, 8) };
        var input = new TextBox { Margin = new Thickness(16, 0), Watermark = "Ваш ответ" };
        var ok = new Button { Content = "Ответить", Margin = new Thickness(16) };
        var answer = "";
        ok.Click += (_, _) => { answer = input.Text ?? ""; dlg.Close(1); };
        var box = new StackPanel();
        box.Children.Add(q); box.Children.Add(input); box.Children.Add(ok);
        dlg.Content = box;
        await dlg.ShowDialog<int>(this);
        return answer;
    }
}
