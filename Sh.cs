using System.Diagnostics;
using System.Text;

// Запуск программ и PowerShell с ограничением по времени
static class Sh
{
    public static async Task<(int code, string output)> Run(string file, string args, string? cwd, int timeoutSec, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(file, args)
        {
            WorkingDirectory = cwd ?? Directory.GetCurrentDirectory(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        using var p = Process.Start(psi)!;
        var sb = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSec));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            if (ct.IsCancellationRequested) throw;
            lock (sb) sb.AppendLine($"[прервано по времени: {timeoutSec} с]");
            return (-1, sb.ToString());
        }
        p.WaitForExit();   // дочитать вывод
        return (p.ExitCode, sb.ToString());
    }

    // PowerShell: скрипт передаётся в Base64, поэтому кавычки и кириллица не ломаются
    public static Task<(int code, string output)> RunPs(string script, string? cwd, int timeoutSec, CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows())
            return Run("bash", "-lc \"" + script.Replace("\"", "\\\"") + "\"", cwd, timeoutSec, ct);
        var full = "[Console]::OutputEncoding=[Text.Encoding]::UTF8;$ProgressPreference='SilentlyContinue';" + script;
        var b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(full));
        return Run("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + b64, cwd, timeoutSec, ct);
    }
}
