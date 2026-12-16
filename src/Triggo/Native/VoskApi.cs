using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Triggo.Native;

/// <summary>
/// Vosk ses motoruna (libvosk.dll) doğrudan bağlantı. NuGet'teki hazır C# sarmalayıcı metinleri Windows'un eski
/// kod sayfasıyla gönderiyordu: komut listesindeki ç, ş, ı, ğ, ü, ö bozuluyor ve motor o kelimeleri atıyordu.
/// Burada komut listesi UTF-8 gider, sonuçlar UTF-8 okunur. libvosk.dll'i Voice.EnsureNative yükler.
/// </summary>
static class VoskApi
{
    const string Lib = "libvosk";

    [DllImport(Lib)] public static extern void vosk_set_log_level(int level);
    // Dosya yolları: libvosk dosyaları dar karakterli (ANSI) yolla açar
    [DllImport(Lib)] public static extern IntPtr vosk_model_new([MarshalAs(UnmanagedType.LPStr)] string path);
    [DllImport(Lib)] public static extern void vosk_model_free(IntPtr model);
    [DllImport(Lib)] public static extern IntPtr vosk_spk_model_new([MarshalAs(UnmanagedType.LPStr)] string path);
    [DllImport(Lib)] public static extern void vosk_spk_model_free(IntPtr model);
    [DllImport(Lib)] public static extern IntPtr vosk_recognizer_new(IntPtr model, float rate);
    [DllImport(Lib)] public static extern IntPtr vosk_recognizer_new_spk(IntPtr model, float rate, IntPtr spk);
    [DllImport(Lib)] public static extern IntPtr vosk_recognizer_new_grm(IntPtr model, float rate, byte[] grammarUtf8);
    [DllImport(Lib)] public static extern void vosk_recognizer_set_spk_model(IntPtr rec, IntPtr spk);
    [DllImport(Lib)] public static extern void vosk_recognizer_set_words(IntPtr rec, int words);
    [DllImport(Lib)] public static extern int vosk_recognizer_accept_waveform(IntPtr rec, byte[] data, int length);
    [DllImport(Lib)] public static extern IntPtr vosk_recognizer_result(IntPtr rec);
    [DllImport(Lib)] public static extern IntPtr vosk_recognizer_final_result(IntPtr rec);
    [DllImport(Lib)] public static extern void vosk_recognizer_reset(IntPtr rec);
    [DllImport(Lib)] public static extern void vosk_recognizer_free(IntPtr rec);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetShortPathNameW")]
    static extern int GetShortPathName(string longPath, StringBuilder shortPath, int size);

    /// <summary>Türkçe harfli klasör yolları için kısa (8.3, sadece İngilizce harfli) yolu verir; yoksa yolun kendisi.</summary>
    public static string NativePath(string path)
    {
        if (path.All(c => c < 128)) return path;
        var sb = new StringBuilder(1024);
        var n = GetShortPathName(path, sb, sb.Capacity);
        return n > 0 && n < sb.Capacity ? sb.ToString() : path;
    }

    public static byte[] Utf8Z(string s) => Encoding.UTF8.GetBytes(s + "\0");

    public static string Read(IntPtr p) => p == IntPtr.Zero ? "" : Marshal.PtrToStringUTF8(p) ?? "";
}

/// <summary>Dil modeli (yaklaşık 300 MB bellek). Bir kez yüklenir, birçok tanıyıcı paylaşabilir.</summary>
public sealed class VoskModel : IDisposable
{
    internal IntPtr Handle;

    public VoskModel(string dir)
    {
        Handle = VoskApi.vosk_model_new(VoskApi.NativePath(dir));
        if (Handle == IntPtr.Zero) throw new InvalidOperationException("Ses modeli yüklenemedi: " + dir);
    }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero) VoskApi.vosk_model_free(Handle);
        Handle = IntPtr.Zero;
        GC.SuppressFinalize(this);
    }

    ~VoskModel() => Dispose();
}

/// <summary>Konuşanı tanıma modeli (ses parmak izi).</summary>
public sealed class VoskSpkModel : IDisposable
{
    internal IntPtr Handle;

    public VoskSpkModel(string dir)
    {
        Handle = VoskApi.vosk_spk_model_new(VoskApi.NativePath(dir));
        if (Handle == IntPtr.Zero) throw new InvalidOperationException("Ses tanıma modeli yüklenemedi: " + dir);
    }

    public void Dispose()
    {
        if (Handle != IntPtr.Zero) VoskApi.vosk_spk_model_free(Handle);
        Handle = IntPtr.Zero;
        GC.SuppressFinalize(this);
    }

    ~VoskSpkModel() => Dispose();
}

/// <summary>Konuşmayı yazıya çeviren tanıyıcı.</summary>
public sealed class VoskRecognizer : IDisposable
{
    IntPtr _h;

    public VoskRecognizer(VoskModel model, float rate) => _h = Check(VoskApi.vosk_recognizer_new(model.Handle, rate));

    public VoskRecognizer(VoskModel model, float rate, VoskSpkModel spk) => _h = Check(VoskApi.vosk_recognizer_new_spk(model.Handle, rate, spk.Handle));

    /// <param name="grammarJson">Sadece bu sözler: ["sesi kapat", "[unk]"]. UTF-8 olarak gider.</param>
    public VoskRecognizer(VoskModel model, float rate, string grammarJson) =>
        _h = Check(VoskApi.vosk_recognizer_new_grm(model.Handle, rate, VoskApi.Utf8Z(grammarJson)));

    static IntPtr Check(IntPtr h) => h != IntPtr.Zero ? h : throw new InvalidOperationException("Ses tanıyıcı oluşturulamadı");

    public static void SetLogLevel(int level) => VoskApi.vosk_set_log_level(level);

    public void SetWords(bool on) => VoskApi.vosk_recognizer_set_words(_h, on ? 1 : 0);
    public void SetSpkModel(VoskSpkModel spk) => VoskApi.vosk_recognizer_set_spk_model(_h, spk.Handle);

    /// <summary>Ses parçasını verir. true: bir konuşma bitti, sonucu <see cref="Result"/> ile alınabilir.</summary>
    public bool AcceptWaveform(byte[] data, int length) => VoskApi.vosk_recognizer_accept_waveform(_h, data, length) > 0;

    public string Result() => VoskApi.Read(VoskApi.vosk_recognizer_result(_h));
    public string FinalResult() => VoskApi.Read(VoskApi.vosk_recognizer_final_result(_h));
    public void Reset() => VoskApi.vosk_recognizer_reset(_h);

    public void Dispose()
    {
        if (_h != IntPtr.Zero) VoskApi.vosk_recognizer_free(_h);
        _h = IntPtr.Zero;
        GC.SuppressFinalize(this);
    }

    ~VoskRecognizer() => Dispose();
}
