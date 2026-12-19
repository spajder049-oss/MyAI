using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// Голос Akvin: синтезатор речи Windows -> выбранное аудиоустройство.
// Если это виртуальный микрофон (например VB-Cable), мод Simple Voice Chat в игре «слышит» Akvin как микрофон.
static class Voice
{
    const uint WaveMapper = 0xFFFFFFFF;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WaveOutCaps
    {
        public ushort wMid, wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public uint dwFormats;
        public ushort wChannels, wReserved1;
        public uint dwSupport;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveFormatEx
    {
        public ushort wFormatTag, nChannels;
        public uint nSamplesPerSec, nAvgBytesPerSec;
        public ushort nBlockAlign, wBitsPerSample, cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WaveHdr
    {
        public IntPtr lpData;
        public uint dwBufferLength, dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags, dwLoops;
        public IntPtr lpNext, reserved;
    }

    [DllImport("winmm.dll")] static extern uint waveOutGetNumDevs();
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] static extern uint waveOutGetDevCapsW(UIntPtr id, ref WaveOutCaps caps, uint size);
    [DllImport("winmm.dll")] static extern uint waveOutOpen(out IntPtr h, uint deviceId, ref WaveFormatEx fmt, IntPtr cb, IntPtr inst, uint flags);
    [DllImport("winmm.dll")] static extern uint waveOutPrepareHeader(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern uint waveOutWrite(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern uint waveOutUnprepareHeader(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern uint waveOutClose(IntPtr h);

    // Первый пункт: устройство по умолчанию. Остальные: все устройства вывода звука.
    public static List<string> Devices()
    {
        var l = new List<string> { "По умолчанию (колонки)" };
        if (!OperatingSystem.IsWindows()) return l;
        try
        {
            uint n = waveOutGetNumDevs();
            for (uint i = 0; i < n; i++)
            {
                var caps = new WaveOutCaps();
                if (waveOutGetDevCapsW((UIntPtr)i, ref caps, (uint)Marshal.SizeOf<WaveOutCaps>()) == 0) l.Add(caps.szPname);
            }
        }
        catch { }
        return l;
    }

    static Task chain = Task.CompletedTask;
    static readonly object gate = new();

    // Реплики говорятся по очереди, одна за другой
    public static void Say(string text, int deviceIndex, Action<string>? log = null)
    {
        lock (gate) { chain = chain.ContinueWith(_ => SpeakAsync(text, deviceIndex, log)).Unwrap(); }
    }

    static string Clean(string t)
    {
        t = Regex.Replace(t ?? "", @"https?://\S+", " ");
        t = Regex.Replace(t, @"\[\[[^\]]*\]\]", " ");
        t = Regex.Replace(t, @"\s+", " ").Trim();
        return t.Length > 400 ? t.Substring(0, 400) : t;
    }

    public static async Task SpeakAsync(string text, int deviceIndex, Action<string>? log = null)
    {
        try
        {
            text = Clean(text);
            if (text.Length == 0) return;
            if (!OperatingSystem.IsWindows()) { log?.Invoke("Голос работает только в Windows."); return; }
            var wav = Path.Combine(Path.GetTempPath(), "akvin_tts_" + Guid.NewGuid().ToString("N") + ".wav");
            var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
            var ps = string.Join("\n", new[]
            {
                "Add-Type -AssemblyName System.Speech",
                "$s=New-Object System.Speech.Synthesis.SpeechSynthesizer",
                "try{$s.SelectVoiceByHints([System.Speech.Synthesis.VoiceGender]::NotSet,[System.Speech.Synthesis.VoiceAge]::NotSet,0,[Globalization.CultureInfo]'ru-RU')}catch{}",
                "$t=[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('" + b64 + "'))",
                "$s.SetOutputToWaveFile('" + wav + "')",
                "$s.Speak($t)",
                "$s.Dispose()"
            });
            await Sh.RunPs(ps, null, 90, CancellationToken.None);
            if (!File.Exists(wav)) { log?.Invoke("Не получилось озвучить: в Windows нет голоса синтезатора речи."); return; }
            try { await Task.Run(() => PlayWav(wav, deviceIndex)); }
            finally { try { File.Delete(wav); } catch { } }
        }
        catch (Exception ex) { log?.Invoke("Голос: " + ex.Message); }
    }

    // Проигрывает WAV (PCM) на выбранное устройство. Перед речью и после неё добавлена тишина,
    // чтобы микрофон в игре успел «включиться» и не обрезал начало и конец фразы.
    static void PlayWav(string path, int deviceIndex)
    {
        var bytes = File.ReadAllBytes(path);
        int pos = 12, dataOff = -1, dataLen = 0;
        var fmt = new WaveFormatEx();
        while (pos + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, pos, 4);
            int len = BitConverter.ToInt32(bytes, pos + 4);
            if (id == "fmt ")
            {
                fmt.wFormatTag = BitConverter.ToUInt16(bytes, pos + 8);
                fmt.nChannels = BitConverter.ToUInt16(bytes, pos + 10);
                fmt.nSamplesPerSec = BitConverter.ToUInt32(bytes, pos + 12);
                fmt.nAvgBytesPerSec = BitConverter.ToUInt32(bytes, pos + 16);
                fmt.nBlockAlign = BitConverter.ToUInt16(bytes, pos + 20);
                fmt.wBitsPerSample = BitConverter.ToUInt16(bytes, pos + 22);
                fmt.cbSize = 0;
            }
            else if (id == "data")
            {
                dataOff = pos + 8;
                dataLen = Math.Min(len, bytes.Length - dataOff);
                break;
            }
            pos += 8 + len + (len & 1);
        }
        if (dataOff < 0 || fmt.wFormatTag != 1 || fmt.nBlockAlign == 0) throw new InvalidDataException("Неподдерживаемый формат звука");

        int pre = (int)(fmt.nAvgBytesPerSec * 0.25) / fmt.nBlockAlign * fmt.nBlockAlign;
        int post = (int)(fmt.nAvgBytesPerSec * 0.5) / fmt.nBlockAlign * fmt.nBlockAlign;
        int total = pre + dataLen + post;
        var buf = new byte[total];
        Array.Copy(bytes, dataOff, buf, pre, dataLen);

        uint dev = deviceIndex <= 0 ? WaveMapper : (uint)(deviceIndex - 1);
        if (waveOutOpen(out var h, dev, ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0)
            throw new InvalidOperationException("Не удалось открыть аудиоустройство");
        IntPtr data = Marshal.AllocHGlobal(total);
        IntPtr hdr = Marshal.AllocHGlobal(Marshal.SizeOf<WaveHdr>());
        try
        {
            Marshal.Copy(buf, 0, data, total);
            var wh = new WaveHdr { lpData = data, dwBufferLength = (uint)total };
            Marshal.StructureToPtr(wh, hdr, false);
            uint sz = (uint)Marshal.SizeOf<WaveHdr>();
            waveOutPrepareHeader(h, hdr, sz);
            waveOutWrite(h, hdr, sz);
            int flagsOff = (int)Marshal.OffsetOf<WaveHdr>("dwFlags");
            for (int i = 0; i < 6000; i++)
            {
                if ((Marshal.ReadInt32(hdr, flagsOff) & 1) != 0) break;   // WHDR_DONE: звук доиграл
                Thread.Sleep(100);
            }
            waveOutUnprepareHeader(h, hdr, sz);
        }
        finally
        {
            waveOutClose(h);
            Marshal.FreeHGlobal(hdr);
            Marshal.FreeHGlobal(data);
        }
    }
}
