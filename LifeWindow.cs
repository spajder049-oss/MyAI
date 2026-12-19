using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using System.Globalization;
using System.Text.RegularExpressions;

// Окно симуляции: Akvin проживает жизнь человека или мухи, а вы наблюдаете
class LifeWindow : Window
{
    readonly string model;
    readonly ComboBox species = new() { ItemsSource = new[] { "Человек", "Муха" }, SelectedIndex = 0, MinWidth = 110 };
    readonly TextBox capital = new() { Watermark = "Капитал (пусто = с нуля)", MinWidth = 190 };
    readonly TextBox startAge = new() { Watermark = "Возраст старта", MinWidth = 120 };
    readonly TextBox eduBox = new() { Watermark = "Образование 0-5", MinWidth = 120 };
    readonly CheckBox useAI = new() { Content = "Решает Akvin", IsChecked = true };
    readonly TextBox scenario = new()
    {
        Watermark = "Как у него всё будет: характер, семья, цели. Например: родился в бедной семье, мечтает стать врачом, любит рыбалку"
    };
    readonly TextBox eventBox = new() { Watermark = "Добавить событие по ходу жизни. Можно с суммой, например: +50000 нашёл клад" };
    readonly Button eventBtn = new() { Content = "Добавить событие", IsEnabled = false };
    readonly Button start = new() { Content = "Начать жизнь" };
    readonly Button pause = new() { Content = "Пауза", IsEnabled = false };
    readonly Button next = new() { Content = "Следующее поколение", IsEnabled = false };
    readonly Button stopBtn = new() { Content = "Стоп", IsEnabled = false };
    readonly Slider speed = new() { Minimum = 0, Maximum = 2000, Value = 400 };
    readonly TextBlock speedLbl = new() { Text = "400 мс на шаг", MinWidth = 110, VerticalAlignment = VerticalAlignment.Center };
    readonly LifeView view = new() { ClipToBounds = true, MinHeight = 320 };
    readonly SelectableTextBlock log = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(10) };
    readonly ScrollViewer scroll;
    readonly TextBlock status = new() { Margin = new Thickness(10, 4), Opacity = 0.7 };
    Life? pending, current;
    bool running, stop, paused, forceDecide;

    public LifeWindow(string model)
    {
        this.model = model;
        Title = "Симуляция жизни Akvin";
        Width = 1100;
        Height = 780;
        scroll = new ScrollViewer { Content = log };
        if (model.Length == 0) { useAI.IsChecked = false; useAI.IsEnabled = false; }

        var row1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row1.Children.Add(species); row1.Children.Add(capital); row1.Children.Add(startAge);
        row1.Children.Add(eduBox); row1.Children.Add(useAI);

        var eventRow = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        eventBox.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(eventBtn, 1);
        eventRow.Children.Add(eventBox); eventRow.Children.Add(eventBtn);

        var row4 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        row4.Children.Add(start); row4.Children.Add(pause); row4.Children.Add(next); row4.Children.Add(stopBtn);

        var top = new StackPanel { Spacing = 6, Margin = new Thickness(8) };
        top.Children.Add(row1); top.Children.Add(scenario); top.Children.Add(eventRow); top.Children.Add(row4);

        var speedRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(10, 0, 10, 6) };
        var lbl = new TextBlock { Text = "Замедление:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        Grid.SetColumn(speed, 1); Grid.SetColumn(speedLbl, 2);
        speedRow.Children.Add(lbl); speedRow.Children.Add(speed); speedRow.Children.Add(speedLbl);
        var bottom = new StackPanel();
        bottom.Children.Add(status); bottom.Children.Add(speedRow);

        var center = new Grid { ColumnDefinitions = new ColumnDefinitions("2*,*") };
        Grid.SetColumn(scroll, 1);
        center.Children.Add(view); center.Children.Add(scroll);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(bottom); root.Children.Add(center);
        Content = root;

        log.Text = "Выберите, кем будет Akvin (человек или муха), заполните поля и нажмите «Начать жизнь».\n" +
                   "Человек: капитал в деньгах (0 = с нуля), возраст старта и образование по желанию. Муха: запас энергии 10-100.\n" +
                   "В поле «Как у него всё будет» опишите характер и цели: Akvin будет учитывать это при выборе.\n" +
                   "Ползунком внизу можно замедлить жизнь, кнопкой «Пауза» остановить.\n\n";

        speed.PropertyChanged += (_, e) =>
        {
            if (e.Property == RangeBase.ValueProperty) speedLbl.Text = $"{(int)speed.Value} мс на шаг";
        };
        start.Click += async (_, _) => { if (!running) { log.Text = ""; await Run(NewLife()); } };
        next.Click += async (_, _) =>
        {
            if (running || pending == null) return;
            var l = pending; pending = null; next.IsEnabled = false;
            await Run(l);
        };
        pause.Click += (_, _) =>
        {
            paused = !paused;
            pause.Content = paused ? "Продолжить" : "Пауза";
            status.Text = paused ? "Пауза." : "";
        };
        stopBtn.Click += (_, _) => { stop = true; paused = false; };
        eventBtn.Click += (_, _) => AddEvent();
    }

    static double Num(string? s) =>
        double.TryParse((s ?? "").Replace(" ", "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    Life NewLife()
    {
        double c = Num(capital.Text);
        if (species.SelectedIndex == 1)
            return new Life { Fly = true, Energy = (int)Math.Clamp(c > 0 ? c : 30, 10, 100) };
        int age = (int)Math.Clamp(Num(startAge.Text), 0, 90);
        int edu = (int)Math.Clamp(Num(eduBox.Text), 0, 5);
        return new Life { Money = Math.Max(0, c), Age = age, Edu = edu, Study = edu * 2 };
    }

    void AddEvent()
    {
        var text = (eventBox.Text ?? "").Trim();
        if (text.Length == 0 || current == null || !current.Alive) return;
        double delta = 0;
        var m = Regex.Match(text, @"([+-])\s?(\d[\d\s]*)");
        if (m.Success) delta = Num(m.Groups[1].Value + m.Groups[2].Value);
        current.Inject(text, delta);
        forceDecide = true;
        eventBox.Text = "";
    }

    void Add(string s) { log.Text += s; scroll.ScrollToEnd(); }

    async Task<int> Decide(Life l)
    {
        status.Text = $"{l.Name} думает (возраст {l.Age})...";
        var scen = (scenario.Text ?? "").Trim();
        var sys = "Ты Akvin и играешь роль персонажа в симуляции жизни, принимаешь решения за него. Ответь ОДНОЙ цифрой выбранного варианта, без пояснений.";
        if (scen.Length > 0) sys += " Характер, цели и обстоятельства персонажа (обязательно учитывай при выборе): " + scen;
        var ev = l.Pending; l.Pending = "";
        var user = l.Prompt() + (ev.Length > 0 ? $"\nТолько что произошло: {ev}" : "");
        try
        {
            var r = await Ollama.Ask(model, sys, user);
            var m = Regex.Match(r, "[1-6]");
            if (m.Success)
            {
                int a = int.Parse(m.Value);
                if (a >= 1 && a <= l.MaxAction) return a;
            }
        }
        catch { }
        return l.AutoChoice();
    }

    async Task Run(Life life)
    {
        running = true; stop = false; paused = false; forceDecide = false;
        current = life;
        pause.Content = "Пауза";
        start.IsEnabled = false; next.IsEnabled = false; stopBtn.IsEnabled = true;
        pause.IsEnabled = true; eventBtn.IsEnabled = true;

        view.L = life; view.Action = 0; view.Caption = ""; view.Hist.Clear();
        view.Push(life.Fly ? life.Energy : life.Money);

        Add($"=== Поколение {life.Gen}: {life.Name}, {(life.Fly ? "муха" : "человек")}. Старт: {life.StartText()} ===\n");
        var scen = (scenario.Text ?? "").Trim();
        if (scen.Length > 0) Add($"Сценарий: {scen}\n");
        try
        {
            int seen = 0, action = 0, step = life.Fly ? 3 : 5;
            while (life.Alive && !stop)
            {
                while (paused && !stop) await Task.Delay(100);
                if (stop) break;

                if (forceDecide || action == 0 || life.Age % step == 0)
                {
                    forceDecide = false;
                    action = life.Forced() ?? (useAI.IsChecked == true ? await Decide(life) : life.AutoChoice());
                    life.Pending = "";
                }

                life.Step(action);
                view.Action = action;
                for (; seen < life.Log.Count; seen++)
                {
                    Add(life.Log[seen] + "\n");
                    view.Caption = life.Log[seen];
                }
                view.Push(life.Fly ? life.Energy : life.Money);
                status.Text = life.Fly ? $"День {life.Age}, энергия {life.Energy}" : $"Возраст {life.Age}, деньги {life.Money:N0}";
                await Task.Delay((int)speed.Value);
            }

            view.InvalidateVisual();
            if (stop && life.Alive) { Add("\n(остановлено)\n"); return; }

            Add($"\nИтог: {life.Stats()}\n");
            if (useAI.IsChecked == true) await Story(life);

            pending = life.NextGen();
            next.IsEnabled = pending != null;
            Add(pending != null
                ? "\nМожно продолжить за потомка: нажмите «Следующее поколение».\n"
                : "\nПотомков нет, род прервался. Начните новую жизнь.\n");
        }
        catch (Exception ex) { Add($"\n[Ошибка: {ex.Message}]\n"); }
        finally
        {
            running = false; start.IsEnabled = true; stopBtn.IsEnabled = false;
            pause.IsEnabled = false; eventBtn.IsEnabled = false;
            status.Text = "Готово.";
        }
    }

    async Task Story(Life life)
    {
        status.Text = "Akvin вспоминает и пишет историю жизни...";
        try
        {
            var scen = (scenario.Text ?? "").Trim();
            var facts = string.Join("\n", life.Log.TakeLast(70));
            var story = await Ollama.Ask(model,
                "Ты Akvin. Расскажи от первого лица историю своей жизни по фактам ниже: 6-9 предложений, в своём характере (остроумно, но с уважением к грустным моментам). Ничего не выдумывай сверх фактов.",
                $"Кто: {(life.Fly ? "муха" : "человек")}. " + (scen.Length > 0 ? $"Сценарий: {scen}. " : "") +
                $"Итог: {life.Stats()}\nФакты:\n{facts}");
            Add($"\nИстория жизни ({life.Name}):\n{story}\n");
        }
        catch { Add("\n(Не удалось получить историю от модели.)\n"); }
    }
}
