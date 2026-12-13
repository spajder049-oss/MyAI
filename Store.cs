using System.Text.Json;

class Item
{
    public string Text { get; set; } = "";
    public string Source { get; set; } = "";
    public float[] Vec { get; set; } = Array.Empty<float>();
    public DateTime Added { get; set; } = DateTime.Now;
}

class Config
{
    public string Topics { get; set; } = "";
    public string Model { get; set; } = "";
}

// Долговременная память ИИ: хранится в папке пользователя (AppData/MyAI)
static class Store
{
    static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyAI");
    static readonly string MemFile = Path.Combine(Dir, "memory.json");
    static readonly string CfgFile = Path.Combine(Dir, "config.json");

    public static List<Item> Items = Load<List<Item>>(MemFile) ?? new();
    public static Config Cfg = Load<Config>(CfgFile) ?? new();

    static T? Load<T>(string path)
    {
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(path)); }
        catch { return default; }
    }

    public static void Save()
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(MemFile, JsonSerializer.Serialize(Items));
        File.WriteAllText(CfgFile, JsonSerializer.Serialize(Cfg));
    }

    static double Cos(float[] a, float[] b)
    {
        double d = 0, x = 0, y = 0;
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        { d += a[i] * b[i]; x += a[i] * a[i]; y += b[i] * b[i]; }
        return d / (Math.Sqrt(x * y) + 1e-9);
    }

    public static List<Item> Find(float[] q, int k = 6, double min = 0.4) =>
        Items.Select(i => (i, s: Cos(q, i.Vec))).Where(t => t.s >= min)
             .OrderByDescending(t => t.s).Take(k).Select(t => t.i).ToList();

    public static async Task<Item> Add(string text, string source)
    {
        var ex = Items.FirstOrDefault(i => i.Text == text);
        if (ex != null) return ex;
        float[] v = Array.Empty<float>();
        try { v = await Ollama.Embed(text); } catch { }
        var it = new Item { Text = text, Source = source, Vec = v };
        Items.Add(it);
        if (Items.Count > 5000) Items.RemoveRange(0, Items.Count - 5000);
        return it;
    }
}
