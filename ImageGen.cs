using System.Diagnostics;

// Рисование картинок через stable-diffusion.cpp (sd-cli.exe), полностью локально.
// Файлы лежат в папке sd рядом с проектом: sd-cli.exe и файл модели (.safetensors / .gguf).
// Если есть sd\cpu\sd-cli.exe, он используется как запасной вариант (когда видеокарта/Vulkan не работает).
static class ImageGen
{
    static readonly string[] Names = { "sd-cli.exe", "sd.exe", "sd-cli", "sd" };
    static readonly string[] Exts = { ".safetensors", ".gguf", ".ckpt" };

    public static string? SdDir() =>
        new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "sd"),
            Path.Combine(AppContext.BaseDirectory, "sd")
        }.FirstOrDefault(Directory.Exists);

    public static string OutDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Akvin");

    static string? FindExe(string dir) =>
        Names.Select(f => Path.Combine(dir, f)).FirstOrDefault(File.Exists);

    static string? FindModel(string dir) =>
        Directory.Exists(dir)
            ? Directory.GetFiles(dir).FirstOrDefault(f => Exts.Any(e => f.EndsWith(e, StringComparison.OrdinalIgnoreCase)))
            : null;

    // null = всё готово, иначе понятное объяснение, чего не хватает
    public static string? NotReady()
    {
        var dir = SdDir();
        if (dir == null) return "Папка sd не найдена. Искала в: " + Directory.GetCurrentDirectory();
        if (FindExe(dir) == null && FindExe(Path.Combine(dir, "cpu")) == null)
            return "В папке " + dir + " нет программы sd-cli.exe.";
        if (!File.Exists(Path.Combine(dir, "args.txt")) && FindModel(dir) == null)
            return "В папке " + dir + " нет файла модели (.safetensors).";
        return null;
    }

    public static async Task<(string? path, string log)> Run(string prompt)
    {
        var dir = SdDir();
        if (dir == null) return (null, "Папка sd не найдена.");

        var exes = new List<string>();
        var main = FindExe(dir); if (main != null) exes.Add(main);
        var cpu = FindExe(Path.Combine(dir, "cpu")); if (cpu != null) exes.Add(cpu);
        if (exes.Count == 0) return (null, "В папке sd нет sd-cli.exe.");

        var args = new List<string>();
        var argsFile = Path.Combine(dir, "args.txt");
        if (File.Exists(argsFile))
        {
            // Свои параметры (для других моделей): пути без пробелов, относительно папки sd
            args.AddRange(File.ReadAllText(argsFile).Split(new[] { ' ', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
        }
        else
        {
            var model = FindModel(dir);
            if (model == null) return (null, "В папке sd нет файла модели (.safetensors).");
            args.AddRange(new[] { "-m", model, "--steps", "4", "--cfg-scale", "1.0", "-W", "512", "-H", "512" });
        }

        Directory.CreateDirectory(OutDir);
        var outFile = Path.Combine(OutDir, $"akvin_{DateTime.Now:yyyyMMdd_HHmmss}.png");

        var all = "";
        foreach (var exe in exes)
        {
            var (ok, log) = await Exec(exe, dir, args, prompt, outFile);
            if (ok) return (outFile, log);
            all += $"[{Path.GetFileName(Path.GetDirectoryName(exe))}] {log}\n";
        }
        return (null, all);
    }

    static async Task<(bool ok, string log)> Exec(string exe, string workDir, List<string> args, string prompt, string outFile)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("-p"); psi.ArgumentList.Add(prompt);
        psi.ArgumentList.Add("-o"); psi.ArgumentList.Add(outFile);
        try
        {
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEndAsync();
            var e = p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            var log = await o + await e;
            return (File.Exists(outFile), log + $"\n(код выхода {p.ExitCode})");
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
