using System.Text;
using System.Text.RegularExpressions;

record UnityEditorInfo(string Version, string Exe);

// Всё про Unity: поиск редактора, создание проекта с готовым шаблоном игры, проверка компиляции и сборка
static class UnityKit
{
    public static string CustomEditor = "";

    public static List<UnityEditorInfo> FindEditors()
    {
        var list = new List<UnityEditorInfo>();
        if (!string.IsNullOrWhiteSpace(CustomEditor) && File.Exists(CustomEditor))
            list.Add(new UnityEditorInfo(VersionFromPath(CustomEditor), CustomEditor));
        string[] roots =
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Unity", "Hub", "Editor"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Unity", "Hub", "Editor")
        };
        foreach (var r in roots)
        {
            if (!Directory.Exists(r)) continue;
            foreach (var d in Directory.GetDirectories(r))
            {
                var exe = Path.Combine(d, "Editor", "Unity.exe");
                if (File.Exists(exe)) list.Add(new UnityEditorInfo(Path.GetFileName(d), exe));
            }
        }
        var single = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Editor", "Unity.exe");
        if (File.Exists(single)) list.Add(new UnityEditorInfo("unknown", single));
        return list;
    }

    static string VersionFromPath(string p)
    {
        var m = Regex.Match(p, @"\d{4}\.\d+\.\d+[a-z]\d+");
        return m.Success ? m.Value : "unknown";
    }

    public static UnityEditorInfo? Pick()
    {
        var l = FindEditors();
        return l.Count == 0 ? null : l[0];
    }

    static readonly string[] Modules =
    {
        "ai", "androidjni", "animation", "assetbundle", "audio", "cloth", "director", "imageconversion", "imgui", "jsonserialize",
        "particlesystem", "physics", "physics2d", "screencapture", "terrain", "terrainphysics", "tilemap", "ui", "uielements", "umbra",
        "unitywebrequest", "unitywebrequestassetbundle", "unitywebrequestaudio", "unitywebrequesttexture", "unitywebrequestwww",
        "vehicles", "video", "wind"
    };

    public static string CreateProject(string workspace, string name, string template, string editorVersion)
    {
        var safe = Regex.Replace(name ?? "", @"[^\w\- ]", "").Trim();
        if (safe.Length == 0) safe = "AkvinGame";
        var dir = Path.Combine(workspace, safe);
        for (int n = 2; Directory.Exists(dir); n++) dir = Path.Combine(workspace, safe + "_" + n);
        Directory.CreateDirectory(Path.Combine(dir, "Assets", "Scripts"));
        Directory.CreateDirectory(Path.Combine(dir, "Assets", "Editor"));
        Directory.CreateDirectory(Path.Combine(dir, "Packages"));
        Directory.CreateDirectory(Path.Combine(dir, "ProjectSettings"));

        var deps = string.Join(",\n", Modules.Select(m => "    \"com.unity.modules." + m + "\": \"1.0.0\""));
        File.WriteAllText(Path.Combine(dir, "Packages", "manifest.json"), "{\n  \"dependencies\": {\n" + deps + "\n  }\n}\n");
        if (editorVersion.Length > 0 && editorVersion != "unknown")
            File.WriteAllText(Path.Combine(dir, "ProjectSettings", "ProjectVersion.txt"), "m_EditorVersion: " + editorVersion + "\n");
        File.WriteAllText(Path.Combine(dir, "Assets", "Scripts", "AkvinKit.cs"), KitCs);
        File.WriteAllText(Path.Combine(dir, "Assets", "Editor", "AkvinBuild.cs"), BuildCs);

        var (file, code) = (template ?? "empty").ToLowerInvariant() switch
        {
            "shooter" => ("ShooterGame.cs", ShooterCs),
            "platformer" => ("PlatformerGame.cs", PlatformerCs),
            "collector" => ("CollectorGame.cs", CollectorCs),
            _ => ("GameMain.cs", EmptyCs)
        };
        File.WriteAllText(Path.Combine(dir, "Assets", "Scripts", file), code);
        File.WriteAllText(Path.Combine(dir, ".gitignore"), "Library/\nTemp/\nObj/\nLogs/\nUserSettings/\nBuild/\n");
        return dir;
    }

    static string Tail(string s, int n) => s.Length <= n ? s : s.Substring(s.Length - n);

    // Разбор журнала Unity: ошибки компиляции, чужой экземпляр, лицензия
    static string Interpret(string logFile, int code)
    {
        var text = File.Exists(logFile) ? File.ReadAllText(logFile) : "";
        if (text.Contains("another Unity instance is running", StringComparison.OrdinalIgnoreCase))
            return "Проект уже открыт в окне Unity. Закройте это окно Unity и повторите.";
        if (text.Contains("No valid Unity Editor license", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Failed to activate", StringComparison.OrdinalIgnoreCase))
            return "У Unity нет активной лицензии. Откройте Unity Hub, войдите в аккаунт и активируйте бесплатную лицензию Personal, потом повторите.";
        var errs = Regex.Matches(text, @"^(Assets|Packages)[^\r\n]*\(\d+,\d+\): error CS\d+:[^\r\n]*", RegexOptions.Multiline)
            .Select(m => m.Value.Trim()).Distinct().Take(15).ToList();
        if (errs.Count > 0) return "ОШИБКИ КОМПИЛЯЦИИ:\n" + string.Join("\n", errs);
        if (code != 0) return $"Unity завершился с кодом {code}. Конец журнала:\n" + Tail(text, 1500);
        return "OK";
    }

    public static async Task<string> Compile(string project, string exe, CancellationToken ct, Action<string> log)
    {
        var logFile = Path.Combine(Path.GetTempPath(), "akvin_unity_" + Guid.NewGuid().ToString("N") + ".log");
        log("Запускаю Unity в фоне, чтобы проверить код (в первый раз 2-5 минут)...");
        var (code, _) = await Sh.Run(exe, $"-batchmode -nographics -quit -projectPath \"{project}\" -logFile \"{logFile}\"", project, 900, ct);
        return Interpret(logFile, code);
    }

    public static async Task<string> Build(string project, string exe, CancellationToken ct, Action<string> log)
    {
        var logFile = Path.Combine(Path.GetTempPath(), "akvin_unity_" + Guid.NewGuid().ToString("N") + ".log");
        log("Собираю игру в exe (несколько минут)...");
        var (code, _) = await Sh.Run(exe,
            $"-batchmode -nographics -quit -projectPath \"{project}\" -buildTarget StandaloneWindows64 -executeMethod AkvinBuild.BuildWindows -logFile \"{logFile}\"",
            project, 1800, ct);
        var r = Interpret(logFile, code);
        var game = Path.Combine(project, "Build", "Game.exe");
        if (r == "OK") return File.Exists(game) ? "Игра собрана: " + game : "Unity не создал Game.exe. Конец журнала:\n" + Tail(File.Exists(logFile) ? File.ReadAllText(logFile) : "", 1200);
        return r;
    }

    // ---------------- Файлы проекта ----------------

    const string KitCs = """
using UnityEngine;

// Помощники Akvin: быстро делать спрайты, прямоугольники и подписи без ассетов
public static class Akv
{
    static Sprite white;

    // Белый квадрат 1x1 единица мира (красится через SpriteRenderer.color)
    public static Sprite WhiteSprite()
    {
        if (white == null) white = Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
        return white;
    }

    // Цветной прямоугольник (2D). size в единицах мира.
    public static GameObject Quad(Color color, Vector2 pos, Vector2 size, string name = "Quad", int order = 0)
    {
        var go = new GameObject(name);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = WhiteSprite();
        sr.color = color;
        sr.sortingOrder = order;
        go.transform.position = pos;
        go.transform.localScale = new Vector3(size.x, size.y, 1f);
        return go;
    }

    // Камера для 2D-игры
    public static Camera Cam2D(float size = 6f, Color? bg = null)
    {
        var cam = Camera.main;
        if (cam == null)
        {
            var go = new GameObject("Main Camera");
            go.tag = "MainCamera";
            cam = go.AddComponent<Camera>();
        }
        cam.orthographic = true;
        cam.orthographicSize = size;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = bg ?? new Color(0.07f, 0.07f, 0.12f);
        cam.transform.position = new Vector3(0f, 0f, -10f);
        return cam;
    }

    // Подпись на экране (вызывать из OnGUI)
    public static void Label(Rect r, string text, int size = 22, Color? color = null)
    {
        var st = new GUIStyle(GUI.skin.label) { fontSize = size };
        st.normal.textColor = color ?? Color.white;
        GUI.Label(r, text, st);
    }
}
""";

    const string BuildCs = """
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;

// Служебный скрипт Akvin: создаёт сцену и собирает игру в Build/Game.exe
public static class AkvinBuild
{
    const string ScenePath = "Assets/Scenes/Main.unity";

    [InitializeOnLoadMethod]
    static void EnsureScene()
    {
        EditorApplication.delayCall += () => { if (!File.Exists(ScenePath)) CreateScene(); };
    }

    public static void CreateScene()
    {
        Directory.CreateDirectory("Assets/Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
    }

    public static void BuildWindows()
    {
        if (!File.Exists(ScenePath)) CreateScene();
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = "Build/Game.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };
        var report = BuildPipeline.BuildPlayer(opts);
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) EditorApplication.Exit(1);
    }
}
""";

    const string EmptyCs = """
using UnityEngine;

// Пустой шаблон: игра строится кодом при запуске, Akvin дописывает её здесь
public class GameMain : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot() { new GameObject("GameMain").AddComponent<GameMain>(); }

    void Start()
    {
        Akv.Cam2D(6f);
        Akv.Quad(Color.white, Vector2.zero, Vector2.one, "Hello");
    }

    void OnGUI()
    {
        Akv.Label(new Rect(12, 8, 600, 40), "Новый проект Akvin");
    }
}
""";

    const string ShooterCs = """
using System.Collections.Generic;
using UnityEngine;

// Шаблон: космический шутер сверху. Двигаться: WASD или стрелки. Стрелять: левая кнопка мыши или пробел. Заново: R.
public class ShooterGame : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot() { new GameObject("ShooterGame").AddComponent<ShooterGame>(); }

    class Mob { public GameObject go; public Vector2 vel; public float life; }

    Camera cam;
    GameObject player;
    readonly List<Mob> bullets = new List<Mob>();
    readonly List<Mob> enemies = new List<Mob>();
    float shootCd, spawnCd;
    int score, lives = 3;
    bool over;

    void Start()
    {
        cam = Akv.Cam2D(6f);
        player = Akv.Quad(Color.cyan, Vector2.zero, new Vector2(0.8f, 0.8f), "Player", 5);
    }

    void Restart()
    {
        foreach (var b in bullets) Destroy(b.go);
        foreach (var e in enemies) Destroy(e.go);
        bullets.Clear();
        enemies.Clear();
        player.transform.position = Vector3.zero;
        score = 0; lives = 3; over = false; spawnCd = 0f;
    }

    Vector2 RandomEdge()
    {
        float w = cam.orthographicSize * cam.aspect + 1f, h = cam.orthographicSize + 1f;
        switch (Random.Range(0, 4))
        {
            case 0: return new Vector2(-w, Random.Range(-h, h));
            case 1: return new Vector2(w, Random.Range(-h, h));
            case 2: return new Vector2(Random.Range(-w, w), h);
            default: return new Vector2(Random.Range(-w, w), -h);
        }
    }

    void Update()
    {
        if (over) { if (Input.GetKeyDown(KeyCode.R)) Restart(); return; }

        Vector2 mv = new Vector2(Input.GetAxisRaw("Horizontal"), Input.GetAxisRaw("Vertical"));
        if (mv.sqrMagnitude > 1f) mv.Normalize();
        Vector3 pos = player.transform.position + (Vector3)(mv * 7f * Time.deltaTime);
        float maxX = cam.orthographicSize * cam.aspect - 0.5f, maxY = cam.orthographicSize - 0.5f;
        pos.x = Mathf.Clamp(pos.x, -maxX, maxX);
        pos.y = Mathf.Clamp(pos.y, -maxY, maxY);
        player.transform.position = pos;

        Vector3 m = cam.ScreenToWorldPoint(Input.mousePosition);
        m.z = 0f;
        Vector2 aim = (Vector2)(m - player.transform.position);
        if (aim.sqrMagnitude > 0.0001f) aim.Normalize(); else aim = Vector2.up;
        player.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(aim.y, aim.x) * Mathf.Rad2Deg);

        shootCd -= Time.deltaTime;
        if ((Input.GetMouseButton(0) || Input.GetKey(KeyCode.Space)) && shootCd <= 0f)
        {
            shootCd = 0.16f;
            var bullet = new Mob { go = Akv.Quad(Color.yellow, pos, new Vector2(0.3f, 0.15f), "Bullet", 4), vel = aim * 16f, life = 1.6f };
            bullet.go.transform.rotation = player.transform.rotation;
            bullets.Add(bullet);
        }

        spawnCd -= Time.deltaTime;
        if (spawnCd <= 0f)
        {
            spawnCd = Mathf.Max(0.3f, 1.1f - score * 0.012f);
            enemies.Add(new Mob { go = Akv.Quad(new Color(1f, 0.3f, 0.3f), RandomEdge(), new Vector2(0.7f, 0.7f), "Enemy", 3), life = 999f });
        }

        for (int i = bullets.Count - 1; i >= 0; i--)
        {
            var b = bullets[i];
            b.go.transform.position += (Vector3)(b.vel * Time.deltaTime);
            b.life -= Time.deltaTime;
            if (b.life <= 0f) { Destroy(b.go); bullets.RemoveAt(i); }
        }

        for (int i = enemies.Count - 1; i >= 0; i--)
        {
            var e = enemies[i];
            Vector2 dir = ((Vector2)player.transform.position - (Vector2)e.go.transform.position).normalized;
            e.go.transform.position += (Vector3)(dir * (2.2f + score * 0.03f) * Time.deltaTime);

            bool hit = false;
            for (int j = bullets.Count - 1; j >= 0 && !hit; j--)
            {
                if (Vector2.Distance(bullets[j].go.transform.position, e.go.transform.position) < 0.5f)
                {
                    Destroy(bullets[j].go);
                    bullets.RemoveAt(j);
                    hit = true;
                }
            }
            if (hit) { Destroy(e.go); enemies.RemoveAt(i); score++; continue; }

            if (Vector2.Distance(player.transform.position, e.go.transform.position) < 0.65f)
            {
                Destroy(e.go);
                enemies.RemoveAt(i);
                lives--;
                if (lives <= 0) over = true;
            }
        }
    }

    void OnGUI()
    {
        Akv.Label(new Rect(12, 8, 500, 40), "Счёт: " + score + "    Жизни: " + lives);
        if (over) Akv.Label(new Rect(Screen.width / 2f - 260, Screen.height / 2f - 40, 520, 80), "Игра окончена. Счёт " + score + ". R: заново", 28);
    }
}
""";

    const string PlatformerCs = """
using System.Collections.Generic;
using UnityEngine;

// Шаблон: платформер. Бег: A/D или стрелки. Прыжок: пробел или W. Соберите все монеты. Заново: R.
public class PlatformerGame : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot() { new GameObject("PlatformerGame").AddComponent<PlatformerGame>(); }

    Camera cam;
    GameObject player;
    Rigidbody2D rb;
    BoxCollider2D col;
    readonly List<GameObject> all = new List<GameObject>();
    readonly List<GameObject> coins = new List<GameObject>();
    readonly List<GameObject> enemies = new List<GameObject>();
    readonly List<float> enemyDir = new List<float>();
    readonly List<Vector2> enemyRange = new List<Vector2>();
    int total, collected, lives = 3;
    bool won;
    readonly Vector2 spawn = new Vector2(-12f, -2.5f);

    static Vector2 GetVel(Rigidbody2D r)
    {
#if UNITY_6000_0_OR_NEWER
        return r.linearVelocity;
#else
        return r.velocity;
#endif
    }

    static void SetVel(Rigidbody2D r, Vector2 v)
    {
#if UNITY_6000_0_OR_NEWER
        r.linearVelocity = v;
#else
        r.velocity = v;
#endif
    }

    GameObject Platform(float x, float y, float w, float h)
    {
        var go = Akv.Quad(new Color(0.3f, 0.7f, 0.35f), new Vector2(x, y), new Vector2(w, h), "Platform", 1);
        go.AddComponent<BoxCollider2D>();
        all.Add(go);
        return go;
    }

    void AddEnemy(float x, float y, float minX, float maxX)
    {
        var e = Akv.Quad(new Color(0.8f, 0.15f, 0.15f), new Vector2(x, y), new Vector2(0.8f, 0.8f), "Enemy", 3);
        all.Add(e);
        enemies.Add(e);
        enemyDir.Add(1f);
        enemyRange.Add(new Vector2(minX, maxX));
    }

    void Start()
    {
        cam = Akv.Cam2D(6f, new Color(0.45f, 0.7f, 0.95f));
        Build();
    }

    void Build()
    {
        foreach (var g in all) if (g != null) Destroy(g);
        all.Clear(); coins.Clear(); enemies.Clear(); enemyDir.Clear(); enemyRange.Clear();
        collected = 0; lives = 3; won = false;

        Platform(0f, -4f, 40f, 1f);
        Platform(-3f, -1.5f, 4f, 0.5f);
        Platform(3f, 0.5f, 4f, 0.5f);
        Platform(9f, -1f, 4f, 0.5f);
        Platform(15f, 1.5f, 4f, 0.5f);

        foreach (var p in new[] { new Vector2(-3f, -0.5f), new Vector2(3f, 1.5f), new Vector2(9f, 0f), new Vector2(15f, 2.5f), new Vector2(0f, -2.5f), new Vector2(7f, -2.5f) })
        {
            var c = Akv.Quad(Color.yellow, p, new Vector2(0.45f, 0.45f), "Coin", 2);
            coins.Add(c);
            all.Add(c);
        }
        total = coins.Count;
        AddEnemy(4f, -3.1f, 2f, 8f);
        AddEnemy(12f, -3.1f, 10f, 17f);

        player = Akv.Quad(new Color(0.95f, 0.35f, 0.2f), spawn, new Vector2(0.8f, 1f), "Player", 5);
        rb = player.AddComponent<Rigidbody2D>();
        rb.gravityScale = 2.5f;
        rb.freezeRotation = true;
        col = player.AddComponent<BoxCollider2D>();
        col.sharedMaterial = new PhysicsMaterial2D { friction = 0f, bounciness = 0f };
        all.Add(player);
    }

    bool Grounded()
    {
        var hits = Physics2D.OverlapBoxAll((Vector2)player.transform.position + Vector2.down * 0.55f, new Vector2(0.6f, 0.1f), 0f);
        foreach (var h in hits) if (h != col && !h.isTrigger) return true;
        return false;
    }

    void Hurt()
    {
        lives--;
        if (lives <= 0) { Build(); return; }
        SetVel(rb, Vector2.zero);
        player.transform.position = spawn;
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.R)) { Build(); return; }
        if (won) return;

        float h = Input.GetAxisRaw("Horizontal");
        Vector2 v = GetVel(rb);
        v.x = h * 6f;
        if ((Input.GetKeyDown(KeyCode.Space) || Input.GetKeyDown(KeyCode.W) || Input.GetKeyDown(KeyCode.UpArrow)) && Grounded()) v.y = 12f;
        SetVel(rb, v);

        for (int i = coins.Count - 1; i >= 0; i--)
        {
            if (Vector2.Distance(coins[i].transform.position, player.transform.position) < 0.8f)
            {
                Destroy(coins[i]);
                coins.RemoveAt(i);
                collected++;
            }
        }
        if (collected >= total) won = true;

        for (int i = 0; i < enemies.Count; i++)
        {
            var e = enemies[i];
            var p = e.transform.position;
            p.x += enemyDir[i] * 2f * Time.deltaTime;
            if (p.x < enemyRange[i].x) enemyDir[i] = 1f;
            if (p.x > enemyRange[i].y) enemyDir[i] = -1f;
            e.transform.position = p;
            if (Vector2.Distance(e.transform.position, player.transform.position) < 0.8f) { Hurt(); break; }
        }
        if (player.transform.position.y < -10f) Hurt();

        cam.transform.position = new Vector3(player.transform.position.x, Mathf.Max(player.transform.position.y, -1f), -10f);
    }

    void OnGUI()
    {
        Akv.Label(new Rect(12, 8, 600, 40), "Монеты: " + collected + "/" + total + "    Жизни: " + lives);
        if (won) Akv.Label(new Rect(Screen.width / 2f - 260, Screen.height / 2f - 40, 520, 80), "Победа! R: заново", 32);
    }
}
""";

    const string CollectorCs = """
using System.Collections.Generic;
using UnityEngine;

// Шаблон: 3D «собери кубы». Ходьба: WASD или стрелки, прыжок: пробел. Избегайте красных шаров. Заново: R.
public class CollectorGame : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot() { new GameObject("CollectorGame").AddComponent<CollectorGame>(); }

    CharacterController cc;
    GameObject player;
    Camera cam;
    readonly List<GameObject> all = new List<GameObject>();
    readonly List<GameObject> cubes = new List<GameObject>();
    readonly List<GameObject> hunters = new List<GameObject>();
    float velY, timeLeft;
    int score, lives;
    bool over;

    static GameObject Prim(PrimitiveType t, Color c, Vector3 pos, Vector3 scale)
    {
        var go = GameObject.CreatePrimitive(t);
        go.transform.position = pos;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().material.color = c;
        return go;
    }

    static Vector3 RandomSpot(float r) { return new Vector3(Random.Range(-r, r), 0.6f, Random.Range(-r, r)); }

    void Start()
    {
        cam = Camera.main;
        if (cam == null)
        {
            var g = new GameObject("Main Camera");
            g.tag = "MainCamera";
            cam = g.AddComponent<Camera>();
        }
        var light = new GameObject("AkvinLight").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        Build();
    }

    void Build()
    {
        foreach (var g in all) if (g != null) Destroy(g);
        all.Clear(); cubes.Clear(); hunters.Clear();

        all.Add(Prim(PrimitiveType.Plane, new Color(0.25f, 0.55f, 0.3f), Vector3.zero, new Vector3(4f, 1f, 4f)));

        player = Prim(PrimitiveType.Capsule, new Color(0.2f, 0.5f, 1f), new Vector3(0f, 1f, 0f), Vector3.one);
        Destroy(player.GetComponent<CapsuleCollider>());
        cc = player.AddComponent<CharacterController>();
        cc.height = 2f;
        cc.radius = 0.5f;
        all.Add(player);

        for (int i = 0; i < 12; i++)
        {
            var c = Prim(PrimitiveType.Cube, Color.yellow, RandomSpot(17f), Vector3.one * 0.7f);
            Destroy(c.GetComponent<BoxCollider>());
            cubes.Add(c);
            all.Add(c);
        }
        for (int i = 0; i < 3; i++)
        {
            var h = Prim(PrimitiveType.Sphere, new Color(0.9f, 0.2f, 0.2f), RandomSpot(15f), Vector3.one * 1.2f);
            Destroy(h.GetComponent<SphereCollider>());
            hunters.Add(h);
            all.Add(h);
        }
        score = 0; lives = 3; timeLeft = 60f; over = false; velY = 0f;
    }

    void Update()
    {
        if (Input.GetKeyDown(KeyCode.R)) { Build(); return; }
        if (over) return;
        timeLeft -= Time.deltaTime;
        if (timeLeft <= 0f) { over = true; return; }

        Vector3 input = new Vector3(Input.GetAxisRaw("Horizontal"), 0f, Input.GetAxisRaw("Vertical"));
        if (input.sqrMagnitude > 1f) input.Normalize();
        Vector3 fwd = cam.transform.forward; fwd.y = 0f; fwd.Normalize();
        Vector3 right = cam.transform.right; right.y = 0f; right.Normalize();
        Vector3 move = (fwd * input.z + right * input.x) * 7f;
        if (cc.isGrounded) { velY = -1f; if (Input.GetKeyDown(KeyCode.Space)) velY = 7f; }
        else velY -= 20f * Time.deltaTime;
        move.y = velY;
        cc.Move(move * Time.deltaTime);

        Vector3 target = player.transform.position + new Vector3(0f, 9f, -10f);
        cam.transform.position = Vector3.Lerp(cam.transform.position, target, 6f * Time.deltaTime);
        cam.transform.LookAt(player.transform.position + Vector3.up);

        for (int i = cubes.Count - 1; i >= 0; i--)
        {
            cubes[i].transform.Rotate(0f, 90f * Time.deltaTime, 0f);
            if (Vector3.Distance(cubes[i].transform.position, player.transform.position) < 1.2f)
            {
                Destroy(cubes[i]);
                cubes.RemoveAt(i);
                score++;
            }
        }
        if (cubes.Count == 0) over = true;

        foreach (var h in hunters)
        {
            Vector3 d = player.transform.position - h.transform.position;
            d.y = 0f;
            h.transform.position += d.normalized * (2.5f + score * 0.1f) * Time.deltaTime;
            if (d.magnitude < 1.1f)
            {
                lives--;
                h.transform.position = RandomSpot(15f);
                if (lives <= 0) over = true;
            }
        }

        if (player.transform.position.y < -5f)
        {
            cc.enabled = false;
            player.transform.position = new Vector3(0f, 1f, 0f);
            cc.enabled = true;
        }
    }

    void OnGUI()
    {
        Akv.Label(new Rect(12, 8, 700, 40), "Кубы: " + score + "    Жизни: " + lives + "    Время: " + Mathf.CeilToInt(Mathf.Max(0f, timeLeft)));
        if (over) Akv.Label(new Rect(Screen.width / 2f - 280, Screen.height / 2f - 40, 560, 80), (cubes.Count == 0 ? "Победа! " : "Игра окончена. ") + "Кубов: " + score + ". R: заново", 30);
    }
}
""";
}
