using System.Diagnostics;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;

class MapData
{
    public int R = 16;
    public double Yaw;
    public string[] Pal = Array.Empty<string>();
    public string[] Rows = Array.Empty<string>();
    public List<(int, int, char)> Ents = new();
}

class Agent
{
    public string Name = "";
    public string Role = "solo";
    public Process Proc = null!;
    public string Viewer = "";
    public string InfoText = "Akvin: не в игре";
    public bool Online;
    public MapData? Map;
    public bool Alive => Proc != null && !Proc.HasExited;
}

class McUi
{
    public bool Voice { get; set; }
    public int Device { get; set; }
    public bool Real { get; set; }
    public string ClientNick { get; set; } = "Akvin";
    public int AiMode { get; set; }
    public string Army { get; set; } = "3";
    public string SelfName { get; set; } = "Akvin";
    public string MotherName { get; set; } = "Mama_Akvin";
    public string SonName { get; set; } = "Akvin_Jr";
    public int Mode { get; set; }
    public string Host { get; set; } = "mc.reallyworld.ru";
    public string Port { get; set; } = "25565";
    public int Auth { get; set; }
    public string Owner { get; set; } = "";
    public bool Safe { get; set; } = true;
    public bool Eula { get; set; }
    public int GameMode { get; set; }
    public string LanPort { get; set; } = "";
    public string Seed { get; set; } = "";
}

// Меню Minecraft: свой мир на компьютере или чужой сервер по IP, Akvin как игрок, вид её глазами
class MinecraftWindow : Window
{
    readonly ComboBox modeBox = new() { ItemsSource = new[] { "Мой мир на этом компьютере (создаст бот)", "Мир из моей игры (Открыть для сети)", "Чужой сервер по IP" }, SelectedIndex = 0, MinWidth = 330 };
    readonly TextBox ownerBox = new() { Watermark = "Ваш ник в Minecraft", MinWidth = 190 };

    // свой мир
    readonly ComboBox versionBox = new() { MinWidth = 120 };
    readonly ComboBox gameModeBox = new() { ItemsSource = new[] { "Выживание", "Творчество" }, SelectedIndex = 0, MinWidth = 130 };
    readonly TextBox seedBox = new() { Watermark = "Seed мира (пусто = случайный)", MinWidth = 230 };
    readonly CheckBox eulaBox = new() { Content = "Принимаю EULA Minecraft (aka.ms/MinecraftEULA)" };
    readonly Button newWorldBtn = new() { Content = "Создать новый мир" };
    readonly Button continueBtn = new() { Content = "Продолжить выживание" };
    readonly Button stopServerBtn = new() { Content = "Остановить мир", IsEnabled = false };

    // чужой сервер
    readonly TextBox hostBox = new() { Text = "mc.reallyworld.ru", Watermark = "IP или адрес сервера", MinWidth = 230 };
    readonly ComboBox presetBox = new() { ItemsSource = new[] { "mc.reallyworld.ru", "localhost" }, PlaceholderText = "Примеры", MinWidth = 160 };
    readonly TextBox portBox = new() { Text = "25565", Watermark = "Порт", MinWidth = 80 };
    readonly ComboBox authBox = new() { ItemsSource = new[] { "Без аккаунта (просто ник)", "Microsoft (лицензия)" }, SelectedIndex = 0, MinWidth = 200 };
    readonly TextBox passBox = new() { PasswordChar = '*', Watermark = "Пароль для /login (если просит сервер)", MinWidth = 280 };
    readonly CheckBox safeBox = new() { Content = "Осторожный режим (не копать, не крафтить и не драться)", IsChecked = true };

    // общее
    readonly Button connectBtn = new() { Content = "Подключить Akvin" };
    readonly Button disconnectBtn = new() { Content = "Отключить", IsEnabled = false };
    readonly Button viewBtn = new() { Content = "Смотреть глазами Akvin", IsEnabled = false };
    readonly TextBox sayBox = new() { Watermark = "Сказать Akvin (как в чате игры), например: иди за мной" };
    readonly Button sayBtn = new() { Content = "Отправить", IsEnabled = false };
    readonly SelectableTextBlock info = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Text = "Akvin: не в игре" };
    readonly SelectableTextBlock log = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(10) };
    readonly ScrollViewer scroll;
    readonly TextBlock status = new() { Margin = new Thickness(10, 4), Opacity = 0.7 };
    readonly StackPanel localBox = new();
    readonly StackPanel remoteBox = new() { IsVisible = false };
    readonly StackPanel lanBox = new() { IsVisible = false };
    readonly TextBox lanPortBox = new() { Watermark = "Порт из чата игры", MinWidth = 150 };
    readonly ComboBox aiModeBox = new() { ItemsSource = new[] { "Один Akvin", "Армия Akvin", "Семья Akvin (мама, ИИ, сын)" }, SelectedIndex = 0, MinWidth = 260 };
    readonly TextBox armyBox = new() { Text = "3", Watermark = "1-10", MinWidth = 70 };
    readonly TextBox motherBox = new() { Text = "Mama_Akvin", Watermark = "Имя мамы", MinWidth = 150 };
    readonly TextBox selfBox = new() { Text = "Akvin", Watermark = "Имя самого ИИ", MinWidth = 150 };
    readonly TextBox sonBox = new() { Text = "Akvin_Jr", Watermark = "Имя сына", MinWidth = 150 };
    readonly WrapPanel armyRow = new() { IsVisible = false };
    readonly WrapPanel familyRow = new() { IsVisible = false };
    readonly ComboBox watchBox = new() { MinWidth = 170 };
    readonly ComboBox targetBox = new() { ItemsSource = new[] { "Всем" }, SelectedIndex = 0, MinWidth = 130 };
    readonly TextBlock aiHint = new() { Text = "На чужом сервере проверьте правила: боты могут быть запрещены, аккаунты блокируются. Боты заходят по одному и молчат в чате.", Opacity = 0.75, IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
    readonly TextBlock roster = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
    public string Model = "";
    readonly CheckBox voiceBox = new() { Content = "Голос Akvin (Simple Voice Chat)" };
    readonly ComboBox deviceBox = new() { MinWidth = 300 };
    readonly Button voiceTestBtn = new() { Content = "Проверить голос" };
    readonly TextBlock voiceHint = new()
    {
        TextWrapping = Avalonia.Media.TextWrapping.Wrap,
        Opacity = 0.75,
        Margin = new Thickness(0, 0, 0, 6),
        Text = "Akvin произносит свои ответы вслух. Чтобы она говорила В ИГРЕ в Simple Voice Chat: поставьте бесплатный виртуальный кабель VB-Cable (vb-audio.com), выберите здесь «CABLE Input», а в настройках Simple Voice Chat в Akvin Client выберите микрофон «CABLE Output» и режим «Активация голосом»."
    };
    readonly CheckBox realBox = new() { Content = "Настоящий клиент Minecraft (Akvin Client)" };
    readonly ComboBox clientVerBox = new() { MinWidth = 220 };
    readonly TextBox clientNickBox = new() { Text = "Akvin", Watermark = "Ник в игре", MinWidth = 130 };
    readonly Button voiceModsBtn = new() { Content = "Установить Fabric + Simple Voice Chat" };
    readonly Button clientFolderBtn = new() { Content = "Папка клиента (mods)" };
    readonly TextBox pilotBox = new() { Watermark = "Попросить Akvin сделать в клиенте, например: построй каменный дом рядом", MinWidth = 470 };
    readonly Button pilotBtn = new() { Content = "Akvin, сделай" };
    readonly WrapPanel realRow = new() { IsVisible = false };
    readonly WrapPanel pilotRow = new() { IsVisible = false };
    Process? realProc;
    readonly Button updateBtn = new() { Content = "Обновить компоненты бота" };
    readonly MapView map = new() { Width = 330, Height = 330, ClipToBounds = true, HorizontalAlignment = HorizontalAlignment.Left };

    Process? srv;
    readonly List<Agent> agents = new();
    bool working;
    readonly Dictionary<string, string> manifest = new();

    static string? FindDir(string name) =>
        new[] { Path.Combine(Directory.GetCurrentDirectory(), name), Path.Combine(AppContext.BaseDirectory, name) }
            .FirstOrDefault(Directory.Exists);

    static string McDir => FindDir("minecraft") ?? Path.Combine(Directory.GetCurrentDirectory(), "minecraft");
    static string ServerDir => Path.Combine(McDir, "server");
    static string UiFile => Path.Combine(McDir, "mc_ui.json");

    static T M<T>(T c) where T : Control { c.Margin = new Thickness(0, 0, 8, 6); return c; }
    static TextBlock L(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 6) };

    public MinecraftWindow()
    {
        Title = "Akvin в Minecraft";
        Width = 1180;
        Height = 820;
        scroll = new ScrollViewer { Content = log };

        var modeRow = new WrapPanel();
        modeRow.Children.Add(L("Режим:")); modeRow.Children.Add(M(modeBox)); modeRow.Children.Add(M(ownerBox));

        var aiRow = new WrapPanel();
        aiRow.Children.Add(L("ИИ:")); aiRow.Children.Add(M(aiModeBox)); aiRow.Children.Add(aiHint);
        armyRow.Children.Add(L("Сколько бойцов в армии (1-10):")); armyRow.Children.Add(M(armyBox));
        familyRow.Children.Add(L("Мама:")); familyRow.Children.Add(M(motherBox));
        familyRow.Children.Add(L("Сам ИИ:")); familyRow.Children.Add(M(selfBox));
        familyRow.Children.Add(L("Сын:")); familyRow.Children.Add(M(sonBox));

        var localRow = new WrapPanel();
        localRow.Children.Add(L("Версия:")); localRow.Children.Add(M(versionBox)); localRow.Children.Add(M(gameModeBox));
        localRow.Children.Add(M(seedBox)); localRow.Children.Add(M(eulaBox));
        var localBtns = new WrapPanel();
        localBtns.Children.Add(M(newWorldBtn)); localBtns.Children.Add(M(continueBtn)); localBtns.Children.Add(M(stopServerBtn));
        localBox.Children.Add(localRow); localBox.Children.Add(localBtns);

        var remoteRow = new WrapPanel();
        remoteRow.Children.Add(M(hostBox)); remoteRow.Children.Add(M(presetBox)); remoteRow.Children.Add(M(portBox));
        remoteRow.Children.Add(M(authBox)); remoteRow.Children.Add(M(passBox)); remoteRow.Children.Add(M(safeBox));
        remoteBox.Children.Add(remoteRow);

        var lanRow = new WrapPanel();
        lanRow.Children.Add(L("В своей игре: Esc -> Открыть для сети -> Открыть мир для сети. Номер порта появится в чате:"));
        lanRow.Children.Add(M(lanPortBox));
        lanBox.Children.Add(lanRow);

        deviceBox.ItemsSource = Voice.Devices();
        deviceBox.SelectedIndex = 0;
        var voiceRow = new WrapPanel();
        voiceRow.Children.Add(M(voiceBox)); voiceRow.Children.Add(L("Куда говорить:")); voiceRow.Children.Add(M(deviceBox)); voiceRow.Children.Add(M(voiceTestBtn));
        var clientRow = new WrapPanel();
        clientRow.Children.Add(M(realBox));
        realRow.Children.Add(L("Версия игры:")); realRow.Children.Add(M(clientVerBox));
        realRow.Children.Add(M(clientNickBox)); realRow.Children.Add(M(voiceModsBtn)); realRow.Children.Add(M(clientFolderBtn));
        pilotRow.Children.Add(M(pilotBox)); pilotRow.Children.Add(M(pilotBtn));

        var actions = new WrapPanel();
        actions.Children.Add(M(connectBtn)); actions.Children.Add(M(disconnectBtn)); actions.Children.Add(M(viewBtn)); actions.Children.Add(M(updateBtn));

        var top = new StackPanel { Margin = new Thickness(8) };
        top.Children.Add(modeRow); top.Children.Add(aiRow); top.Children.Add(armyRow); top.Children.Add(familyRow); top.Children.Add(localBox); top.Children.Add(lanBox); top.Children.Add(remoteBox); top.Children.Add(voiceRow); top.Children.Add(voiceHint); top.Children.Add(clientRow); top.Children.Add(realRow); top.Children.Add(pilotRow); top.Children.Add(actions);

        var sayRow = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(8, 0, 8, 8) };
        targetBox.Margin = new Thickness(0, 0, 8, 0);
        sayBox.Margin = new Thickness(0, 0, 8, 0);
        Grid.SetColumn(sayBox, 1);
        Grid.SetColumn(sayBtn, 2);
        sayRow.Children.Add(targetBox); sayRow.Children.Add(sayBox); sayRow.Children.Add(sayBtn);
        var bottom = new StackPanel();
        bottom.Children.Add(status); bottom.Children.Add(sayRow);

        var leftCol = new StackPanel { Margin = new Thickness(10, 4, 0, 0) };
        var watchRow = new WrapPanel();
        watchRow.Children.Add(L("Смотреть за:")); watchRow.Children.Add(M(watchBox));
        leftCol.Children.Add(watchRow);
        leftCol.Children.Add(roster);
        leftCol.Children.Add(new TextBlock { Text = "Что видит Akvin (вид сверху, север вверху):", Opacity = 0.7, Margin = new Thickness(0, 0, 0, 4) });
        leftCol.Children.Add(map);
        leftCol.Children.Add(new Border { Child = info, Padding = new Thickness(2, 10, 2, 4) });
        var infoBorder = new ScrollViewer { Content = leftCol };
        var center = new Grid { ColumnDefinitions = new ColumnDefinitions("360,*") };
        Grid.SetColumn(scroll, 1);
        center.Children.Add(infoBorder); center.Children.Add(scroll);

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(bottom); root.Children.Add(center);
        Content = root;

        LoadUi();
        log.Text =
            "Здесь можно сыграть с Akvin в Minecraft Java Edition.\n" +
            "• «Мой мир на этом компьютере»: создайте новый мир или продолжите старый. Потом зайдите в игре: Сетевая игра -> Добавить сервер -> localhost (версия игры должна совпадать с выбранной).\n" +
            "• «Чужой сервер по IP»: впишите адрес (например mc.reallyworld.ru) и подключите Akvin. Если сервер просит пароль, введите его в поле, Akvin сама напишет /register или /login.\n" +
            "• «Смотреть глазами Akvin» открывает в браузере вид от первого лица её персонажа.\n" +
            "• «ИИ»: один Akvin, армия из нескольких Akvin (укажите число) или семья: мама, сам ИИ и сын со своими именами и характерами. На чужих серверах проверяйте правила: боты могут быть запрещены.\n" +
            "• Если подглядывать за семьёй (смотреть на неё в игре или нажать «Смотреть глазами»), она будет злиться. Помириться можно словом «прости».\n" +
            "• «Голос Akvin»: она произносит свои ответы вслух (синтезатор Windows) на выбранное устройство. С виртуальным кабелем её слышно в Simple Voice Chat.\n" +
            "• «Настоящий клиент Minecraft»: вместо бота открывается обычная игра «Akvin Client» (установленная у вас версия). Играете в ней вы сами, это и есть перехват управления. Akvin может помогать командами в чат игры (кнопка «Akvin, сделай»), если в мире включены читы.\n\n";

        modeBox.SelectionChanged += (_, _) =>
        {
            localBox.IsVisible = modeBox.SelectedIndex == 0;
            lanBox.IsVisible = modeBox.SelectedIndex == 1;
            remoteBox.IsVisible = modeBox.SelectedIndex == 2;
            UpdateAiHint();
        };
        presetBox.SelectionChanged += (_, _) => { if (presetBox.SelectedItem is string s) hostBox.Text = s; };
        newWorldBtn.Click += async (_, _) => await Guard(() => StartServer(true));
        continueBtn.Click += async (_, _) => await Guard(() => StartServer(false));
        stopServerBtn.Click += async (_, _) => await Guard(StopServer);
        connectBtn.Click += async (_, _) => await Guard(() => realBox.IsChecked == true ? LaunchClient() : ConnectBot());
        realBox.IsCheckedChanged += (_, _) => UpdateRealUi();
        voiceTestBtn.Click += (_, _) => Voice.Say("Привет! Я Akvin. Меня слышно?", deviceBox.SelectedIndex, Log);
        voiceModsBtn.Click += async (_, _) => await Guard(InstallVoiceMods);
        clientFolderBtn.Click += (_, _) =>
        {
            try { Directory.CreateDirectory(Path.Combine(RealClient.GameDir, "mods")); OpenUrl(RealClient.GameDir); } catch { }
        };
        pilotBtn.Click += async (_, _) => await Guard(Pilot);
        disconnectBtn.Click += (_, _) => DisconnectBot();
        aiModeBox.SelectionChanged += (_, _) => { armyRow.IsVisible = aiModeBox.SelectedIndex == 1; familyRow.IsVisible = aiModeBox.SelectedIndex == 2; UpdateAiHint(); };
        watchBox.SelectionChanged += (_, _) => ShowSelected();
        viewBtn.Click += (_, _) => OpenView();
        updateBtn.Click += async (_, _) => await Guard(UpdateBot);
        sayBtn.Click += (_, _) => SendSay();
        sayBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) SendSay(); };

        Opened += async (_, _) => { UpdateRealUi(); await Guard(LoadVersions); };
        Closing += (_, _) => Shutdown();
        RefreshButtons();
    }

    // ---------------- Вспомогательное ----------------
    async Task Guard(Func<Task> f)
    {
        try { await f(); }
        catch (Exception ex) { Log("[ошибка] " + ex.Message); }
        finally { working = false; RefreshButtons(); }
    }

    void Log(string s)
    {
        Dispatcher.UIThread.Post(() =>
        {
            var t = log.Text + s + "\n";
            log.Text = t.Length > 60000 ? t.Substring(t.Length - 40000) : t;
            scroll.ScrollToEnd();
        });
    }

    static void OpenUrl(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { }
    }

    void RefreshButtons()
    {
        bool srvUp = srv != null && !srv.HasExited;
        bool botUp = agents.Any(a => a.Alive) || (realProc != null && !realProc.HasExited);
        newWorldBtn.IsEnabled = !srvUp && !working;
        continueBtn.IsEnabled = !srvUp && !working;
        stopServerBtn.IsEnabled = srvUp;
        connectBtn.IsEnabled = !botUp;
        disconnectBtn.IsEnabled = botUp;
        sayBtn.IsEnabled = botUp;
        if (!botUp) viewBtn.IsEnabled = false;
    }

    static ProcessStartInfo Tool(string name, string args, string dir)
    {
        var psi = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("cmd.exe", $"/c {name} {args}")
            : new ProcessStartInfo(name, args);
        psi.WorkingDirectory = dir;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;
        return psi;
    }

    async Task<(int code, string output)> Run(ProcessStartInfo psi, bool echo = false)
    {
        using var p = Process.Start(psi)!;
        var sb = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) { sb.AppendLine(e.Data); if (echo) Log(e.Data); } };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) { sb.AppendLine(e.Data); if (echo) Log(e.Data); } };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        await p.WaitForExitAsync();
        return (p.ExitCode, sb.ToString());
    }

    // ---------------- Настройки меню ----------------
    void LoadUi()
    {
        try
        {
            var u = JsonSerializer.Deserialize<McUi>(File.ReadAllText(UiFile));
            if (u == null) return;
            modeBox.SelectedIndex = Math.Clamp(u.Mode, 0, 2);
            hostBox.Text = u.Host; portBox.Text = u.Port; authBox.SelectedIndex = Math.Clamp(u.Auth, 0, 1);
            ownerBox.Text = u.Owner; safeBox.IsChecked = u.Safe; eulaBox.IsChecked = u.Eula;
            gameModeBox.SelectedIndex = Math.Clamp(u.GameMode, 0, 1); seedBox.Text = u.Seed;
            lanPortBox.Text = u.LanPort;
            voiceBox.IsChecked = u.Voice;
            if (u.Device >= 0 && u.Device < Voice.Devices().Count) deviceBox.SelectedIndex = u.Device;
            clientNickBox.Text = u.ClientNick;
            realBox.IsChecked = u.Real;
            aiModeBox.SelectedIndex = Math.Clamp(u.AiMode, 0, 2); armyBox.Text = u.Army;
            selfBox.Text = u.SelfName; motherBox.Text = u.MotherName; sonBox.Text = u.SonName;
            armyRow.IsVisible = u.AiMode == 1; familyRow.IsVisible = u.AiMode == 2;
            UpdateAiHint();
            localBox.IsVisible = u.Mode == 0; lanBox.IsVisible = u.Mode == 1; remoteBox.IsVisible = u.Mode == 2;
        }
        catch { }
    }

    void SaveUi()
    {
        try
        {
            Directory.CreateDirectory(McDir);
            var u = new McUi
            {
                Mode = modeBox.SelectedIndex, Host = hostBox.Text ?? "", Port = portBox.Text ?? "25565",
                Auth = authBox.SelectedIndex, Owner = ownerBox.Text ?? "", Safe = safeBox.IsChecked == true,
                Eula = eulaBox.IsChecked == true, GameMode = gameModeBox.SelectedIndex, Seed = seedBox.Text ?? "", LanPort = lanPortBox.Text ?? "", AiMode = aiModeBox.SelectedIndex, Army = armyBox.Text ?? "3", SelfName = selfBox.Text ?? "Akvin", MotherName = motherBox.Text ?? "Mama_Akvin", SonName = sonBox.Text ?? "Akvin_Jr",
                Voice = voiceBox.IsChecked == true, Device = Math.Max(0, deviceBox.SelectedIndex), Real = realBox.IsChecked == true, ClientNick = clientNickBox.Text ?? "Akvin"
            };
            File.WriteAllText(UiFile, JsonSerializer.Serialize(u));
        }
        catch { }
    }

    // ---------------- Node.js и версии ----------------
    async Task<bool> EnsureNode()
    {
        bool have;
        try { have = (await Run(Tool("node", "--version", McDir))).code == 0; } catch { have = false; }
        if (!have)
        {
            Log("Не найден Node.js. Установите версию LTS с nodejs.org, потом откройте это окно снова.");
            OpenUrl("https://nodejs.org");
            return false;
        }
        var pkg = Path.Combine(McDir, "package.json");
        var stamp = Path.Combine(McDir, "node_modules", ".akvin-stamp");
        var want = File.Exists(pkg) ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(pkg))) : "";
        bool upToDate = Directory.Exists(Path.Combine(McDir, "node_modules")) && File.Exists(stamp) && File.ReadAllText(stamp) == want;
        if (!upToDate)
        {
            Log("Устанавливаю или обновляю библиотеки бота (npm install), это займёт пару минут...");
            status.Text = "Устанавливаю библиотеки...";
            var (code, _) = await Run(Tool("npm", "install", McDir), true);
            if (code != 0) { Log("npm install не удался. Проверьте интернет и попробуйте снова."); return false; }
            try { File.WriteAllText(stamp, want); } catch { }
            Log("Библиотеки готовы.");
        }
        return true;
    }

    async Task LoadVersions()
    {
        working = true; RefreshButtons();
        status.Text = "Загружаю список версий...";
        if (!await EnsureNode()) { status.Text = ""; return; }

        var supported = new List<string>();
        try
        {
            var (_, o) = await Run(Tool("node", "bot.js --versions", McDir));
            var line = o.Split('\n').Select(x => x.Trim()).LastOrDefault(x => x.StartsWith("["));
            if (line != null) supported = JsonSerializer.Deserialize<List<string>>(line) ?? new();
        }
        catch { }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        var doc = await http.GetFromJsonAsync<JsonElement>("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json");
        var list = new List<string>();
        foreach (var v in doc.GetProperty("versions").EnumerateArray())
        {
            if (v.GetProperty("type").GetString() != "release") continue;
            var id = v.GetProperty("id").GetString()!;
            manifest[id] = v.GetProperty("url").GetString()!;
            if (supported.Contains(id)) list.Add(id);
        }
        if (list.Count == 0) list = manifest.Keys.Take(6).ToList();
        versionBox.ItemsSource = list.Take(12).ToList();
        versionBox.SelectedIndex = 0;
        Log($"Версии, с которыми умеет играть Akvin: {string.Join(", ", list.Take(6))}. Игра на вашем компьютере должна быть той же версии, что выбрана для мира.");
        status.Text = "Готово.";
    }

    // ---------------- Свой мир (локальный сервер) ----------------
    static void SetProp(string file, string key, string value)
    {
        var lines = File.Exists(file) ? File.ReadAllLines(file).ToList() : new List<string>();
        int i = lines.FindIndex(l => l.StartsWith(key + "="));
        if (i >= 0) lines[i] = key + "=" + value; else lines.Add(key + "=" + value);
        File.WriteAllLines(file, lines);
    }

    static async Task<int> JavaMajor()
    {
        try
        {
            var psi = new ProcessStartInfo("java", "-version")
            { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            var err = await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            var m = Regex.Match(err, "version \"(\\d+)(?:\\.(\\d+))?");
            if (!m.Success) return 0;
            int a = int.Parse(m.Groups[1].Value);
            return a == 1 && m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : a;
        }
        catch { return 0; }
    }

    async Task<(string jar, int java)?> EnsureServerJar(string ver)
    {
        Directory.CreateDirectory(ServerDir);
        var jar = Path.Combine(ServerDir, $"server-{ver}.jar");
        var meta = Path.Combine(ServerDir, $"server-{ver}.java");
        if (File.Exists(jar) && File.Exists(meta) && int.TryParse(File.ReadAllText(meta).Trim(), out var cached))
            return (jar, cached);
        if (!manifest.TryGetValue(ver, out var url)) { Log("Не нашла такую версию в списке Mojang."); return null; }

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        var vj = await http.GetFromJsonAsync<JsonElement>(url);
        var jarUrl = vj.GetProperty("downloads").GetProperty("server").GetProperty("url").GetString()!;
        int java = vj.TryGetProperty("javaVersion", out var jv) ? jv.GetProperty("majorVersion").GetInt32() : 21;

        Log($"Скачиваю сервер Minecraft {ver} с серверов Mojang...");
        status.Text = "Скачиваю сервер...";
        using (var resp = await http.GetAsync(jarUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            resp.EnsureSuccessStatusCode();
            await using var fs = File.Create(jar + ".part");
            await resp.Content.CopyToAsync(fs);
        }
        File.Move(jar + ".part", jar, true);
        File.WriteAllText(meta, java.ToString());
        Log("Сервер скачан.");
        return (jar, java);
    }

    async Task StartServer(bool fresh)
    {
        if (srv != null && !srv.HasExited) { Log("Мир уже запущен."); return; }
        if (eulaBox.IsChecked != true)
        {
            Log("Чтобы запустить мир, прочитайте и отметьте согласие с EULA Minecraft (https://aka.ms/MinecraftEULA).");
            return;
        }
        if (versionBox.SelectedItem is not string ver) { Log("Список версий ещё не загрузился, подождите немного."); return; }

        working = true; RefreshButtons();
        var r = await EnsureServerJar(ver);
        if (r == null) return;
        var (jar, need) = r.Value;

        int have = await JavaMajor();
        if (have == 0 || have < need)
        {
            Log(have == 0
                ? $"Не найдена Java. Для Minecraft {ver} нужна Java {need} или новее. Открываю страницу загрузки (adoptium.net)."
                : $"Java слишком старая: у вас {have}, нужна {need} или новее. Открываю страницу загрузки (adoptium.net).");
            OpenUrl("https://adoptium.net");
            return;
        }

        var world = Path.Combine(ServerDir, "world");
        if (fresh && Directory.Exists(world))
        {
            var old = Path.Combine(ServerDir, "world_old_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            Directory.Move(world, old);
            Log($"Старый мир не удалён, он сохранён в: {old}");
        }
        else if (!fresh && !Directory.Exists(world))
        {
            Log("Сохранённого мира ещё нет, создаю новый.");
        }

        File.WriteAllText(Path.Combine(ServerDir, "eula.txt"), "eula=true\n");
        var props = Path.Combine(ServerDir, "server.properties");
        SetProp(props, "online-mode", "false");
        SetProp(props, "enforce-secure-profile", "false");
        SetProp(props, "server-port", "25565");
        SetProp(props, "motd", "Akvin world");
        SetProp(props, "gamemode", gameModeBox.SelectedIndex == 1 ? "creative" : "survival");
        if (fresh) SetProp(props, "level-seed", (seedBox.Text ?? "").Trim());

        string runJar = jar;
        if (voiceBox.IsChecked == true)
        {
            try
            {
                status.Text = "Готовлю мир с голосовым чатом...";
                runJar = await Fabric.InstallServerVoice(ver, ServerDir, Log);
                Log("Мир запустится на Fabric с Simple Voice Chat. Для голоса в игре тот же мод нужен в клиенте («Установить Fabric + Simple Voice Chat»).");
            }
            catch (Exception ex) { Log("Голосовой чат для мира не поставился: " + ex.Message + " Запускаю обычный мир без голоса."); runJar = jar; }
        }
        var psi = new ProcessStartInfo("java", $"-Xmx2G -jar \"{Path.GetFileName(runJar)}\" nogui")
        {
            WorkingDirectory = ServerDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        var p = Process.Start(psi)!;
        srv = p;
        p.EnableRaisingEvents = true;
        p.OutputDataReceived += (_, e) => { if (e.Data != null) OnServerLine(e.Data, ver); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) Log("[мир] " + e.Data); };
        p.Exited += (_, _) => Dispatcher.UIThread.Post(() => { Log("Мир остановлен."); status.Text = ""; RefreshButtons(); });
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        status.Text = "Запускаю мир (первый раз дольше, создаётся карта)...";
        Log($"Запускаю мир Minecraft {ver} ({(fresh ? "новый" : "продолжение")})...");
    }

    void OnServerLine(string line, string ver)
    {
        Log("[мир] " + line);
        if (line.Contains("Done (") && line.Contains("For help"))
        {
            Dispatcher.UIThread.Post(() => status.Text = "Мир запущен.");
            Log($">>> Мир готов! В Minecraft {ver}: Сетевая игра -> Добавить сервер -> localhost. Потом нажмите «Подключить Akvin».");
        }
    }

    async Task StopServer()
    {
        if (srv == null || srv.HasExited) return;
        Log("Останавливаю мир и сохраняю...");
        try { await srv.StandardInput.WriteLineAsync("stop"); } catch { }
        await Task.WhenAny(srv.WaitForExitAsync(), Task.Delay(30000));
        if (!srv.HasExited) srv.Kill(true);
    }

    async Task UpdateBot()
    {
        if (agents.Any(a => a.Alive)) { Log("Сначала отключите Akvin."); return; }
        if (!await EnsureNode()) return;
        Log("Обновляю mineflayer до последней версии (нужно для новых версий Minecraft)...");
        status.Text = "Обновляю...";
        var (code, _) = await Run(Tool("npm", "install mineflayer@latest mineflayer-pathfinder@latest", McDir), true);
        Log(code == 0 ? "Готово. Теперь можно подключать Akvin." : "Обновление не удалось. Проверьте интернет.");
        status.Text = "";
        await LoadVersions();
    }

    // ---------------- Настоящий клиент «Akvin Client» ----------------
    void UpdateRealUi()
    {
        bool real = realBox.IsChecked == true;
        realRow.IsVisible = real;
        pilotRow.IsVisible = real;
        connectBtn.Content = real ? "Открыть Akvin Client" : "Подключить Akvin";
        if (!real) return;
        var list = RealClient.InstalledVersions();
        clientVerBox.ItemsSource = list;
        var want = versionBox.SelectedItem as string;
        int i = want != null ? list.FindIndex(v => v == want || v.EndsWith("-" + want)) : -1;
        clientVerBox.SelectedIndex = list.Count == 0 ? -1 : Math.Max(0, i);
        if (list.Count == 0)
            Log("Не найдено установленных версий Minecraft. Установите игру через официальный лаунчер и один раз запустите нужную версию (кнопка «Играть»), потом включите этот режим снова.");
    }

    async Task LaunchClient()
    {
        if (realProc != null && !realProc.HasExited) { Log("Akvin Client уже открыт."); return; }
        if (clientVerBox.SelectedItem is not string ver)
        {
            Log("Не выбрана версия игры. Установите Minecraft через официальный лаунчер и запустите нужную версию один раз.");
            return;
        }
        int mode = modeBox.SelectedIndex;
        string? host = null;
        int port = 25565;
        if (mode == 0)
        {
            if (srv != null && !srv.HasExited) host = "localhost";
            else Log("Свой мир ещё не запущен: клиент откроется в главном меню, зайдёте позже по адресу localhost.");
        }
        else if (mode == 1)
        {
            if (int.TryParse(lanPortBox.Text, out var lp) && lp > 0) { host = "localhost"; port = lp; }
        }
        else
        {
            host = (hostBox.Text ?? "").Trim();
            if (host.Length == 0) host = null;
            else if (int.TryParse(portBox.Text, out var pp)) port = pp;
        }
        var nick = Sanitize(clientNickBox.Text, "Akvin");
        status.Text = "Готовлю Akvin Client...";
        var p = await RealClient.Launch(ver, nick, host, port, Log);
        realProc = p;
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            Log("Akvin Client закрыт.");
            int code = 0;
            try { code = p.ExitCode; } catch { }
            if (code != 0) Log("Игра завершилась с ошибкой (код " + code + "). Конец журнала:\n" + RealClient.LogTail());
            RefreshButtons();
        });
        Log($"Akvin Client запущен: версия {ver}, ник {nick}" + (host != null ? $", подключение к {host}:{port}" : "") +
            ". Играете в нём вы сами: это и есть перехват управления. Журнал запуска: " + Path.Combine(RealClient.GameDir, "launch.log"));
        status.Text = "";
        RefreshButtons();
    }

    async Task InstallVoiceMods()
    {
        if (clientVerBox.SelectedItem is not string chosen) { Log("Сначала выберите версию игры."); return; }
        // нужна «чистая» версия игры (например 1.21.1), а не уже готовый профиль Fabric
        var m = Regex.Match(chosen, @"\d+\.\d+(\.\d+)?$");
        var mc = m.Success ? m.Value : chosen;
        working = true; RefreshButtons();
        status.Text = "Ставлю Fabric и Simple Voice Chat для клиента...";
        var id = await Fabric.InstallClientVoice(mc, Log);
        Log($"Готово: профиль {id} и моды лежат в {Path.Combine(RealClient.GameDir, "mods")}. Выберите профиль {id} в списке версий и откройте Akvin Client. В игре зайдите в настройки Simple Voice Chat (клавиша V) и выберите микрофон.");
        UpdateRealUi();
        status.Text = "";
    }

    static readonly Regex BadCmd = new(@"^/(op|deop|stop|ban|ban-ip|pardon|pardon-ip|kick|whitelist|reload|datapack|publish|save-off|save-all|function|perf|debug|jfr|transfer)\b", RegexOptions.IgnoreCase);

    // Проверка команды от нейросети: только чат-команды игры, без опасных и без гигантских /fill
    static string? CheckCommand(string c)
    {
        c = (c ?? "").Trim();
        if (c.Length == 0 || c.Length > 220) return "пустая или слишком длинная";
        if (c[0] != '/' && c[0] != '#') return "это не команда";
        if (BadCmd.IsMatch(c)) return "запрещённая команда";
        var m = Regex.Match(c, @"^/fill\s+(\S+)\s+(\S+)\s+(\S+)\s+(\S+)\s+(\S+)\s+(\S+)", RegexOptions.IgnoreCase);
        if (m.Success)
        {
            double Val(string t, out bool rel)
            {
                rel = t.StartsWith("~");
                var body = rel ? t.Substring(1) : t;
                return double.TryParse(body.Length == 0 ? "0" : body, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
            }
            double vol = 1;
            for (int i = 0; i < 3; i++)
            {
                var a = Val(m.Groups[1 + i].Value, out var ra);
                var b = Val(m.Groups[4 + i].Value, out var rb);
                if (double.IsNaN(a) || double.IsNaN(b) || ra != rb || m.Groups[1 + i].Value.Contains('^')) return "не могу проверить размер /fill";
                vol *= Math.Abs(a - b) + 1;
            }
            if (vol > 4000) return "/fill больше 4000 блоков";
        }
        return null;
    }

    // Akvin «управляет» клиентом: придумывает чат-команды игры и вводит их в окно Akvin Client
    async Task Pilot()
    {
        var req = (pilotBox.Text ?? "").Trim();
        if (req.Length == 0) return;
        if (realProc == null || realProc.HasExited) { Log("Сначала откройте Akvin Client."); return; }
        if (Model.Length == 0) { Log("Нужна модель: выберите её в главном окне и запустите Ollama."); return; }
        status.Text = "Akvin думает, что сделать...";
        var sys =
            "Ты управляешь игроком Minecraft Java через чат игры. Мир свой, читы включены. Верни ТОЛЬКО JSON: {\"say\":\"короткая реплика игроку\",\"commands\":[\"/...\",\"#...\"]}. " +
            "Максимум 12 команд. Разрешены обычные команды Minecraft (/tp, /give, /gamemode, /time set, /weather, /summon, /effect, /setblock, /fill, /clone и подобные) " +
            "и команды мода Baritone с решёткой (#goto x y z, #mine oak_log, #follow player ник, #stop), если мод стоит. " +
            "Запрещено: /op /deop /stop /ban /kick /whitelist /reload /datapack /publish /save-off /function. " +
            "Для построек используй /fill и /setblock с относительными координатами (~ ~ ~), один /fill не больше 4000 блоков. Не выдумывай того, что не просили.";
        string reply;
        try
        {
            reply = await Ollama.Complete(Model, new List<(string role, string content)> { ("system", sys), ("user", req) }, json: true, temp: 0.3);
        }
        catch (Exception ex) { Log("Нет ответа от модели: " + ex.Message); status.Text = ""; return; }

        var cmds = new List<string>();
        var rejected = new List<string>();
        string say = "";
        try
        {
            using var d = JsonDocument.Parse(reply);
            if (d.RootElement.TryGetProperty("say", out var sy)) say = sy.GetString() ?? "";
            if (d.RootElement.TryGetProperty("commands", out var cs) && cs.ValueKind == JsonValueKind.Array)
                foreach (var e in cs.EnumerateArray())
                {
                    var c = (e.GetString() ?? "").Trim();
                    var why = CheckCommand(c);
                    if (why == null && cmds.Count < 12) cmds.Add(c); else rejected.Add(c + "  (" + (why ?? "слишком много") + ")");
                }
        }
        catch { Log("Модель вернула непонятный ответ. Попробуйте переформулировать."); status.Text = ""; return; }
        status.Text = "";
        if (say.Length > 0) { Log("Akvin: " + say); if (voiceBox.IsChecked == true) Voice.Say(say, deviceBox.SelectedIndex, Log); }
        if (rejected.Count > 0) Log("Отклонила команды:\n" + string.Join("\n", rejected));
        if (cmds.Count == 0) { Log("Команд для игры нет."); return; }

        var list = string.Join("\n", cmds.Select((c, i) => (i + 1) + ". " + c));
        if (!await Dialogs.Confirm(this, "Akvin хочет ввести команды в игру",
                "Akvin по очереди введёт в чат игры Akvin Client:\n\n" + list + "\n\nОкно игры выйдет на передний план, курсор трогать не нужно. Остановить: уведите мышь в левый верхний угол экрана или закройте игру.",
                "Ввести в игру"))
        { Log("Отменено."); return; }

        int n = 0;
        foreach (var c in cmds)
        {
            var r = await RealClient.SendChat(c, CancellationToken.None);
            if (r != "ok")
            {
                Log(r == "FAILSAFE" ? "Остановлено: мышь в левом верхнем углу." : "Не нашла окно игры Minecraft. Откройте мир и попробуйте снова.");
                break;
            }
            n++;
            await Task.Delay(700);
        }
        Log($"Введено команд: {n} из {cmds.Count}.");
    }

    // ---------------- Akvin как игрок (один, армия или семья) ----------------
    static readonly Dictionary<char, string> Tr = new()
    {
        ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "e", ['ж'] = "zh", ['з'] = "z",
        ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m", ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r",
        ['с'] = "s", ['т'] = "t", ['у'] = "u", ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sch",
        ['ъ'] = "", ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya"
    };

    // Ник в Minecraft: только латиница, цифры и _, от 3 до 16 символов. Кириллицу переводим в латиницу.
    static string Sanitize(string? s, string fallback)
    {
        var sb = new StringBuilder();
        foreach (var ch in (s ?? "").Trim())
        {
            var lc = char.ToLowerInvariant(ch);
            if (Tr.TryGetValue(lc, out var t))
                sb.Append(char.IsUpper(ch) && t.Length > 0 ? char.ToUpperInvariant(t[0]) + t.Substring(1) : t);
            else if (char.IsAsciiLetterOrDigit(ch) || ch == '_') sb.Append(ch);
            else if (ch == ' ') sb.Append('_');
        }
        var r = sb.ToString();
        if (r.Length > 16) r = r.Substring(0, 16);
        return r.Length >= 3 ? r : fallback;
    }

    static string Uniq(string name, params string[] others)
    {
        var n = name;
        for (int i = 2; others.Contains(n, StringComparer.OrdinalIgnoreCase); i++)
            n = (name.Length > 13 ? name.Substring(0, 13) : name) + "_" + i;
        return n;
    }

    void UpdateAiHint() { aiHint.IsVisible = modeBox.SelectedIndex == 2 && aiModeBox.SelectedIndex != 0; }

    void UpdateRoster()
    {
        roster.Text = agents.Count > 1
            ? "Кто в игре:  " + string.Join("   ", agents.Select(a => $"{a.Name} {(a.Online ? "(в игре)" : "(не в игре)")}"))
            : "";
    }

    Agent? Selected => agents.FirstOrDefault(a => a.Name == (watchBox.SelectedItem as string));

    void ShowSelected()
    {
        var a = Selected;
        info.Text = a?.InfoText ?? "Akvin: не в игре";
        if (a?.Map is { } m) map.Set(m.R, m.Yaw, m.Pal, m.Rows, m.Ents); else map.Clear();
        viewBtn.IsEnabled = a != null && a.Alive && a.Viewer.Length > 0;
    }

    async Task ConnectBot()
    {
        if (agents.Any(a => a.Alive)) { Log("Akvin уже подключена. Сначала нажмите «Отключить»."); return; }
        int mode = modeBox.SelectedIndex;
        bool local = mode == 0, lan = mode == 1, remote = mode == 2;
        if (local && (srv == null || srv.HasExited))
        {
            Log("Сначала запустите мир: «Создать новый мир» или «Продолжить выживание».");
            return;
        }
        if (!await EnsureNode()) return;

        var host = remote ? (hostBox.Text ?? "").Trim() : "localhost";
        if (host.Length == 0) { Log("Введите адрес сервера."); return; }
        int port = local ? 25565 : lan ? (int.TryParse(lanPortBox.Text, out var lp) ? lp : 0) : (int.TryParse(portBox.Text, out var pp) ? pp : 25565);
        if (lan && port == 0) { Log("Введите номер порта из чата игры (появляется после «Открыть мир для сети»)."); return; }
        bool microsoft = remote && authBox.SelectedIndex == 1;
        bool safe = remote && safeBox.IsChecked == true && host != "localhost" && host != "127.0.0.1";

        int kind = aiModeBox.SelectedIndex;
        if (kind != 0 && microsoft)
        {
            Log("Для нескольких ботов через Microsoft нужны отдельные аккаунты, а вход у меня один. Запускаю одного Akvin. Для армии или семьи выберите вход «Без аккаунта (просто ник)», если сервер его разрешает.");
            kind = 0;
        }
        if (kind != 0 && remote)
        {
            Log("Боты заходят на чужой сервер. Проверьте правила сервера: боты могут быть запрещены, а аккаунты блокируются. Заходят по одному с паузой, в чате молчат все, кроме командира.");
            if (safe) Log("Осторожный режим включён: боты не строят, не копают и не дерутся. Чтобы они работали, снимите галочку «Осторожный режим».");
        }

        Dictionary<string, object?> Base(string name, string role, bool viewer, int vport) => new()
        {
            ["host"] = host,
            ["port"] = port,
            ["owner"] = (ownerBox.Text ?? "").Trim(),
            ["version"] = local ? (versionBox.SelectedItem as string ?? "") : "",
            ["auth"] = microsoft ? "microsoft" : "offline",
            ["safe"] = safe,
            ["viewer"] = viewer,
            ["viewerPort"] = vport,
            ["username"] = name,
            ["role"] = role
        };

        var specs = new List<Dictionary<string, object?>>();
        if (kind == 1)
        {
            int n = Math.Clamp(int.TryParse(armyBox.Text, out var nn) ? nn : 3, 1, 10);
            var names = Enumerable.Range(1, n).Select(i => $"Akvin{i}").ToList();
            for (int i = 0; i < n; i++)
            {
                var c = Base(names[i], "army", i == 0, 3007);
                c["squadIndex"] = i; c["squadSize"] = n; c["quiet"] = i > 0; c["siblings"] = names;
                specs.Add(c);
            }
        }
        else if (kind == 2)
        {
            var self = Sanitize(selfBox.Text, "Akvin");
            var mom = Uniq(Sanitize(motherBox.Text, "Mama_Akvin"), self);
            var son = Uniq(Sanitize(sonBox.Text, "Akvin_Jr"), self, mom);
            var names = new[] { self, mom, son };
            var roles = new[] { "self", "mother", "son" };
            for (int i = 0; i < 3; i++)
            {
                var c = Base(names[i], "family", true, 3007 + i);
                c["familyRole"] = roles[i];
                c["squadIndex"] = i; c["squadSize"] = 3;   // общая стройка: «семья, постройте дом»
                c["familyNames"] = new Dictionary<string, string> { ["self"] = self, ["mother"] = mom, ["son"] = son };
                c["siblings"] = names;
                specs.Add(c);
            }
        }
        else specs.Add(Base("Akvin", "solo", true, 3007));

        Directory.CreateDirectory(McDir);
        SaveUi();
        agents.Clear();
        if (specs.Count > 1)
        {
            Log($"Запускаю {specs.Count} ботов: {string.Join(", ", specs.Select(c => (string)c["username"]!))}.");
            if (lan && specs.Count > 6)
                Log("Внимание: в мире из вашей игры («Открыть для сети») обычно максимум 8 игроков, считая вас. Часть ботов может не зайти. Для большой армии лучше режим «Мой мир на этом компьютере».");
        }
        var nameList = specs.Select(c => (string)c["username"]!).ToList();
        watchBox.ItemsSource = nameList;
        watchBox.SelectedIndex = 0;
        targetBox.ItemsSource = new[] { "Всем" }.Concat(nameList).ToList();
        targetBox.SelectedIndex = 0;

        foreach (var c in specs)
        {
            var name = (string)c["username"]!;
            var file = $"cfg_{name}.json";
            File.WriteAllText(Path.Combine(McDir, file), JsonSerializer.Serialize(c));

            var psi = new ProcessStartInfo("node", $"bot.js --auto --config={file}")
            {
                WorkingDirectory = McDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                StandardInputEncoding = new UTF8Encoding(false)
            };
            if (!string.IsNullOrEmpty(passBox.Text)) psi.Environment["AKVIN_PASSWORD"] = passBox.Text!;

            var p = Process.Start(psi)!;
            var agent = new Agent { Name = name, Role = (string)c["role"]!, Proc = p };
            agents.Add(agent);
            p.EnableRaisingEvents = true;
            p.OutputDataReceived += (_, e) => { if (e.Data != null) OnBotLine(agent, e.Data); };
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) Log($"[{agent.Name}] {e.Data}"); };
            p.Exited += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                agent.Online = false; agent.Map = null; agent.InfoText = "Akvin: не в игре";
                UpdateRoster();
                ShowSelected();
                Log($"{agent.Name} отключилась.");
                RefreshButtons();
            });
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            Log($"Подключаю {name} к {host}:{port}...");
            await Task.Delay(remote ? 4000 : 1200);   // по одному, чтобы сервер не отклонил одновременные входы
        }

        UpdateRoster();
        if (specs.Count > 1)
        {
            var launched = agents.ToList();
            _ = Task.Run(async () =>
            {
                await Task.Delay(30000);
                Dispatcher.UIThread.Post(() =>
                {
                    var missing = launched.Where(a => !a.Online).Select(a => a.Name).ToList();
                    Log(missing.Count == 0
                        ? $"Все {launched.Count} в игре."
                        : $"В игре {launched.Count - missing.Count} из {launched.Count}. Не зашли: {string.Join(", ", missing)}. Причину ищите в журнале выше (строки с именем бота). Частые причины: мир закрыт, лимит игроков в мире из вашей игры, версия игры.");
                });
            });
        }
        if (microsoft) Log("Вход через Microsoft: появится ссылка и код, следуйте инструкции (браузер откроется сам).");
        if (safe) Log("Осторожный режим включён: Akvin не копает, не крафтит, не строит и не дерётся. Следование, чат, инвентарь и сон работают.");
        if (kind == 1) Log("Армия готова (Akvin1, Akvin2 и так далее). Командуйте в чате игры или в поле внизу: «армия, за мной», «армия, стройся», «армия, построй большой дом» (строят вместе, сами собирают дерево, ставят дверь и мебель), «армия, атакуй зомби», «армия, добудь дерево», «армия, стоп».");
        if (kind == 2) Log("Семья на связи. Подглядывайте за ней в игре или кнопкой «Смотреть глазами», и она рассердится. Скажите «прости», чтобы помириться. Обращайтесь по именам: мама, сын, Akvin. «Семья, постройте дом» строят втроём.");
        RefreshButtons();
    }

    void OnBotLine(Agent agent, string line)
    {
        if (line.StartsWith("@status "))
        {
            try
            {
                using var d = JsonDocument.Parse(line.Substring(8));
                var text = BuildInfo(d.RootElement);
                bool online = d.RootElement.TryGetProperty("online", out var o) && o.ValueKind == JsonValueKind.True;
                Dispatcher.UIThread.Post(() =>
                {
                    agent.InfoText = text; agent.Online = online;
                    if (agent == Selected) info.Text = text;
                    if (agents.Count > 1) status.Text = $"В игре: {agents.Count(a => a.Online)} из {agents.Count}";
                    UpdateRoster();
                });
            }
            catch { }
            return;
        }
        if (line.StartsWith("@map "))
        {
            try
            {
                using var d = JsonDocument.Parse(line.Substring(5));
                var root = d.RootElement;
                var m = new MapData
                {
                    R = root.GetProperty("r").GetInt32(),
                    Yaw = root.GetProperty("yaw").GetDouble(),
                    Pal = root.GetProperty("pal").EnumerateArray().Select(x => x.GetString() ?? "#000000").ToArray(),
                    Rows = root.GetProperty("rows").EnumerateArray().Select(x => x.GetString() ?? "").ToArray(),
                    Ents = root.GetProperty("ents").EnumerateArray()
                        .Select(x => (x[0].GetInt32(), x[1].GetInt32(), (x[2].GetString() ?? "m")[0])).ToList()
                };
                Dispatcher.UIThread.Post(() => { agent.Map = m; if (agent == Selected) map.Set(m.R, m.Yaw, m.Pal, m.Rows, m.Ents); });
            }
            catch { }
            return;
        }
        if (line.StartsWith("@plan "))
        {
            // командир армии придумал план: раздаём его остальным бойцам
            var json = line.Substring(6);
            foreach (var o in agents.Where(x => x != agent && x.Alive))
            {
                try { o.Proc.StandardInput.WriteLine("plan " + json); } catch { }
            }
            return;
        }
        if (line.StartsWith("@say "))
        {
            var said = line.Substring(5);
            Dispatcher.UIThread.Post(() => { if (voiceBox.IsChecked == true) Voice.Say(said, deviceBox.SelectedIndex, Log); });
            return;
        }
        if (line.StartsWith("@viewer "))
        {
            var url = line.Substring(8).Trim();
            Dispatcher.UIThread.Post(() => { agent.Viewer = url; ShowSelected(); });
            Log($"Вид глазами {agent.Name} готов (выберите её в списке «Смотреть за» и нажмите кнопку).");
            return;
        }
        if (line.StartsWith("@msa "))
        {
            var parts = line.Substring(5).Split(' ', 2);
            Log($"Вход через Microsoft: откройте {parts[0]} и введите код {(parts.Length > 1 ? parts[1] : "")}");
            Dispatcher.UIThread.Post(() => OpenUrl(parts[0]));
            return;
        }
        Log($"[{agent.Name}] {line}");
    }

    static string BuildInfo(JsonElement s)
    {
        bool online = s.TryGetProperty("online", out var o) && o.ValueKind == JsonValueKind.True;
        if (!online) return "Akvin: не в игре";
        string G(string k) => s.TryGetProperty(k, out var v) ? v.ToString() : "?";
        var inv = s.TryGetProperty("inv", out var iv) && iv.ValueKind == JsonValueKind.Array
            ? string.Join(", ", iv.EnumerateArray().Select(x => x.GetString())) : "";
        var role = G("role");
        var mood = role == "family"
            ? (int.TryParse(G("anger"), out var an) ? (an >= 80 ? "в ярости" : an >= 50 ? "злится" : an >= 20 ? "подозревает" : "спокойна") + $" ({an}/100)" : "?")
            : "";
        return $"{G("name")}: в игре" + (role == "army" ? " (боец армии)" : role == "family" ? " (семья)" : "") + "\n" +
               $"Сервер: {G("host")}\n" +
               $"Версия: {G("version")}\n\n" +
               $"Здоровье: {G("health")}/20\n" +
               $"Еда: {G("food")}/20\n" +
               $"Координаты: {G("x")} {G("y")} {G("z")}\n" +
               $"Время: {(G("day") == "True" ? "день" : "ночь")}\n\n" +
               $"Занята: {G("task")}\n" +
               (mood.Length > 0 ? $"Настроение: {mood}\n" : "") +
               $"Защита от мобов: {(G("guard") == "True" ? "вкл" : "выкл")}\n" +
               $"Осторожный режим: {(G("safe") == "True" ? "вкл" : "выкл")}\n\n" +
               $"Инвентарь: {(inv.Length > 0 ? inv : "пусто")}";
    }

    void OpenView()
    {
        var a = Selected;
        if (a == null || a.Viewer.Length == 0) { Log("Вид пока недоступен: подождите, пока Akvin зайдёт в игру (или он не поддерживается для этой версии)."); return; }
        OpenUrl(a.Viewer);
        if (a.Role == "family")
        {
            try { a.Proc.StandardInput.WriteLine("peek"); } catch { }
            Log($"{a.Name} заметила, что вы за ней подглядываете!");
        }
    }

    void DisconnectBot()
    {
        try { if (realProc != null && !realProc.HasExited) realProc.Kill(true); } catch { }
        foreach (var a in agents)
        {
            try { if (a.Alive) a.Proc.Kill(true); } catch { }
        }
    }

    void SendSay()
    {
        var t = (sayBox.Text ?? "").Trim();
        if (t.Length == 0 || !agents.Any(a => a.Alive)) return;
        var target = targetBox.SelectedItem as string;
        bool all = target == null || target == "Всем";
        var list = all ? agents : agents.Where(a => a.Name == target);
        var cmd = all && agents.Count > 1 ? "chatall " : "chat ";   // «chatall»: приказ всем, работают сообща
        foreach (var a in list.Where(x => x.Alive))
        {
            try { a.Proc.StandardInput.WriteLine(cmd + t.Replace('\n', ' ')); } catch { }
        }
        sayBox.Text = "";
    }

    void Shutdown()
    {
        SaveUi();
        DisconnectBot();
        try
        {
            if (srv != null && !srv.HasExited)
            {
                srv.StandardInput.WriteLine("stop");
                if (!srv.WaitForExit(20000)) srv.Kill(true);
            }
        }
        catch { }
    }
}
