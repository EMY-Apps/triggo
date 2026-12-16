using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Triggo.Core;
using Windows.Media.SpeechSynthesis;
using Xunit;
using Xunit.Abstractions;

namespace Triggo.Tests;

/// <summary>
/// Sesli komutları uçtan uca dener: Windows'un Türkçe sesiyle konuşma üretilir, mikrofon yerine dinleyiciye verilir.
/// Bilgisayarda ses paketi (data\voice) ya da Türkçe Windows sesi yoksa hiçbir şey yapmadan geçer.
/// </summary>
public class VoiceRecognitionTests
{
    readonly ITestOutputHelper _out;
    public VoiceRecognitionTests(ITestOutputHelper output) => _out = output;

    static readonly string[] Commands = { "siteye gir", "sesi kıs", "ışıkları kapat", "bilgisayarı yeniden başlat" };

    /// <summary>Proje klasöründeki gerçek ses paketini bulur (testin kendi klasörüne bir şey kopyalanmaz).</summary>
    static string? FindVoiceDir()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var v = Path.Combine(d.FullName, "data", "voice");
            if (File.Exists(Path.Combine(v, "bin", "libvosk.dll")) && Voice.ModelLooksComplete(Path.Combine(v, Voice.ModelFor("tr").Folder))) return v;
        }
        return null;
    }

    static VoiceInformation? TurkishVoice() =>
        SpeechSynthesizer.AllVoices.FirstOrDefault(v => v.Language.StartsWith("tr", StringComparison.OrdinalIgnoreCase));

    /// <summary>Metni konuşur ve 16 kHz, mono, 16 bit ham sese çevirir. <paramref name="volume"/> sessiz mikrofonu taklit eder.</summary>
    static async Task<short[]> Speak(VoiceInformation voice, string text, double volume = 1)
    {
        using var synth = new SpeechSynthesizer { Voice = voice };
        using var stream = await synth.SynthesizeTextToStreamAsync(text);
        using var ms = new MemoryStream();
        await stream.AsStreamForRead().CopyToAsync(ms);
        return ToPcm16k(ms.ToArray(), volume);
    }

    static short[] ToPcm16k(byte[] wav, double volume)
    {
        int channels = 1, rate = 16000, bits = 16, p = 12;
        byte[]? data = null;
        while (p + 8 <= wav.Length)
        {
            var id = System.Text.Encoding.ASCII.GetString(wav, p, 4);
            var size = BitConverter.ToInt32(wav, p + 4);
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(wav, p + 10);
                rate = BitConverter.ToInt32(wav, p + 12);
                bits = BitConverter.ToInt16(wav, p + 22);
            }
            else if (id == "data") { data = wav.AsSpan(p + 8, Math.Min(size, wav.Length - p - 8)).ToArray(); break; }
            p += 8 + size + (size & 1);
        }
        Assert.NotNull(data);
        Assert.Equal(16, bits);
        var frames = data!.Length / 2 / channels;
        var mono = new double[frames];
        for (var i = 0; i < frames; i++)
        {
            double s = 0;
            for (var c = 0; c < channels; c++) s += BitConverter.ToInt16(data, (i * channels + c) * 2);
            mono[i] = s / channels;
        }
        var outLen = (int)((long)frames * 16000 / rate);
        var res = new short[outLen];
        for (var i = 0; i < outLen; i++)
        {
            var src = (double)i * rate / 16000;
            var a = (int)src;
            var b = Math.Min(a + 1, frames - 1);
            var v = (mono[a] + (mono[b] - mono[a]) * (src - a)) * volume;
            res[i] = (short)Math.Clamp(v, short.MinValue, short.MaxValue);
        }
        return res;
    }

    /// <summary>Oda gürültüsü: sabit tohumlu, hafif hışırtı.</summary>
    static short[] Noise(double seconds, double rms, int seed)
    {
        var rnd = new Random(seed);
        var n = (int)(seconds * 16000);
        var r = new short[n];
        for (var i = 0; i < n; i++)
        {
            // iki düzgün sayının toplamı: yaklaşık normal dağılım
            var g = (rnd.NextDouble() + rnd.NextDouble() - 1) * 2.45;
            r[i] = (short)Math.Clamp(g * rms, short.MinValue, short.MaxValue);
        }
        return r;
    }

    static short[] Mix(short[] a, short[] noise)
    {
        var r = new short[a.Length];
        for (var i = 0; i < a.Length; i++) r[i] = (short)Math.Clamp(a[i] + noise[i % noise.Length], short.MinValue, short.MaxValue);
        return r;
    }

    static byte[] Bytes(IEnumerable<short> samples)
    {
        var s = samples.ToArray();
        var b = new byte[s.Length * 2];
        Buffer.BlockCopy(s, 0, b, 0, b.Length);
        return b;
    }

    /// <summary>Gürültülü bir odada: önce sessizlik, sonra söylenenler, aralarında sessizlik.</summary>
    async Task<List<(string heard, string? match, string why)>> Run(VoiceInformation voice, double volume, double noiseRms, params string[] said)
    {
        var parts = new List<short>(Noise(1.5, noiseRms, 1));
        var seed = 2;
        foreach (var text in said)
        {
            var speech = await Speak(voice, text, volume);
            parts.AddRange(Mix(speech, Noise(1, noiseRms, seed++)));
            parts.AddRange(Noise(1.2, noiseRms, seed++));
        }
        var results = Voice.Simulate(Bytes(parts), Commands, Voice.ModelFor("tr"));
        foreach (var r in results) _out.WriteLine($"“{string.Join(" / ", said)}” (ses {volume:0.00}, gürültü {noiseRms}) → duyulan “{r.heard}” → {r.match ?? "(yok)"} · {r.why}");
        return results;
    }

    [Fact]
    public async Task Turkish_commands_are_recognized_from_speech()
    {
        var dir = FindVoiceDir();
        var voice = TurkishVoice();
        if (dir == null || voice == null) { _out.WriteLine("Ses paketi ya da Türkçe Windows sesi yok: atlandı."); return; }

        var oldDir = Voice.Dir;
        var oldLang = Store.Settings.VoiceLanguage;
        Voice.Dir = dir;
        Store.Settings.VoiceLanguage = "tr";
        try
        {
            // Normal ses, sessiz oda
            var r = await Run(voice, 1, 30, "siteye gir");
            Assert.Contains(r, x => x.match == "siteye gir");

            // Kısık mikrofon (ses %12) ve hafif gürültü: eşik onu da duymalı
            r = await Run(voice, 0.12, 25, "sesi kıs");
            Assert.Contains(r, x => x.match == "sesi kıs");

            // Komuttan önce fazladan kelime: yine çalışmalı
            r = await Run(voice, 0.6, 40, "lütfen ışıkları kapat");
            Assert.Contains(r, x => x.match == "ışıkları kapat");

            // Arka arkaya iki komut
            r = await Run(voice, 0.5, 40, "bilgisayarı yeniden başlat", "siteye gir");
            Assert.Contains(r, x => x.match == "bilgisayarı yeniden başlat");
            Assert.Contains(r, x => x.match == "siteye gir");

            // Birebir aynı değil, ama aynı istek: çalışmalı (eş anlamlı fiil, farklı ek, fazladan kelime)
            foreach (var (said, expected) in new[]
            {
                ("sesi biraz kıs", "sesi kıs"), ("web sitesine gir", "siteye gir"), ("sesi azalt", "sesi kıs"),
                ("ışıkları kapa", "ışıkları kapat"), ("ışıkları kapatır mısın", "ışıkları kapat"),
                ("bilgisayarı tekrar başlat", "bilgisayarı yeniden başlat"),
            })
            {
                r = await Run(voice, 0.7, 30, said);
                Assert.Contains(r, x => x.match == expected);
            }

            // Yanlış alarm olmamalı: zıt anlam, komut kelimeleri geçen cümleler, benzeyen başka istekler
            foreach (var said in new[]
            {
                "ışıkları aç", "site çok yavaş açıldı", "telefonu kapat", "bilgisayar oyunu oynadım",
                "dün akşam o siteye girdim ve çok güzel şeyler gördüm", "sekiz", "kapıyı aç",
            })
            {
                r = await Run(voice, 0.7, 30, said);
                Assert.DoesNotContain(r, x => x.match != null);
            }

            // Komut olmayan konuşma hiçbir şeyi çalıştırmamalı
            r = await Run(voice, 0.6, 40, "bugün hava çok güzel ve güneşli");
            Assert.DoesNotContain(r, x => x.match != null);

            // Esnek eşleşme kapalıyken sadece yazılan cümle çalışır
            var exactOnly = Voice.Simulate(Bytes(Mix(await Speak(voice, "siteyi aç", 0.7), Noise(1, 35, 5)).Concat(Noise(1.2, 35, 6))), Commands, Voice.ModelFor("tr"), flexible: false);
            Assert.DoesNotContain(exactOnly, x => x.match != null);

            // Sadece gürültü: hiçbir şey çalışmamalı
            Assert.DoesNotContain(Voice.Simulate(Bytes(Noise(6, 60, 9)), Commands, Voice.ModelFor("tr")), x => x.match != null);
        }
        finally
        {
            Voice.Dir = oldDir;
            Store.Settings.VoiceLanguage = oldLang;
        }
    }

    [Fact]
    public void Turkish_model_vocabulary_is_read_from_graph()
    {
        var dir = FindVoiceDir();
        if (dir == null) return;
        var vocab = Voice.Vocabulary(Path.Combine(dir, Voice.ModelFor("tr").Folder));
        Assert.NotNull(vocab);
        Assert.True(vocab!.Count > 50000);
        Assert.Contains("defterini", vocab);
        Assert.Contains("ışıkları", vocab);
        // Modelin bilmediği biçim, aynı kökten bildiği biçimle dinlenir; hiç karşılığı yoksa uyarılır
        Assert.Equal("siteye aç", Voice.Reduce("siteyi aç", vocab));
        Assert.Equal("bilgisayarı kilitler", Voice.Reduce("bilgisayarı kilitle", vocab));
        Assert.Empty(Voice.UnknownWords("bilgisayarı kilitle", vocab));
        Assert.Equal(new[] { "zorbixi" }, Voice.UnknownWords("zorbixi aç", vocab));
    }

    [Fact]
    public void Grammar_keeps_only_known_words_and_flags_ambiguity()
    {
        var vocab = new HashSet<string> { "siteye", "gir", "aç", "sesi", "kıs" };
        var g = Voice.Grammar.Build(new[] { "siteye gir", "zorbix aç", "sesi kıs", "qwerty sesi kıs" }, vocab);
        Assert.Equal("siteye gir", g.Resolve("siteye gir", out _));
        Assert.Equal("zorbix aç", g.Resolve("aç", out _));                 // "zorbix" duyulamaz, "aç" yeter
        Assert.Null(g.Resolve("sesi kıs", out var why));                    // iki komut aynı kelimelere indi
        Assert.NotEmpty(why);
        Assert.Null(g.Resolve("merhaba", out _));
        Assert.Equal("siteye gir", Voice.Reduce("Siteye gir!", null));      // kelime listesi yoksa dokunulmaz
    }

    [Fact]
    public void Old_and_new_model_layouts_are_both_ready()
    {
        // Türkçe model (0.3) dosyaları kökte tutar, yeniler am/ klasöründe: ikisi de "hazır" sayılmalı
        var root = Path.Combine(Path.GetTempPath(), "makro-model-" + Guid.NewGuid().ToString("N"));
        try
        {
            var flat = Path.Combine(root, "flat");
            var nested = Path.Combine(root, "nested", "am");
            Directory.CreateDirectory(flat);
            Directory.CreateDirectory(nested);
            Assert.False(Voice.ModelLooksComplete(flat));
            File.WriteAllText(Path.Combine(flat, "final.mdl"), "");
            File.WriteAllText(Path.Combine(nested, "final.mdl"), "");
            Assert.True(Voice.ModelLooksComplete(flat));
            Assert.True(Voice.ModelLooksComplete(Path.GetDirectoryName(nested)!));
            Assert.False(Voice.ModelLooksComplete(Path.Combine(root, "yok")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Grammar_json_keeps_letters_as_they_are()
    {
        // Vosk "\u00e7" gibi kaçış kodlarını çözmez: Türkçe harfler olduğu gibi gitmeli
        var json = Voice.GrammarJson(new[] { "ışıkları aç", "sesi başlat", "say \"hi\"" });
        Assert.Equal("[\"ışıkları aç\", \"sesi başlat\", \"say \\\"hi\\\"\", \"[unk]\"]", json);
        Assert.DoesNotContain("\\u", json);
        Assert.Equal(new[] { "ışıkları aç", "sesi başlat", "say \"hi\"", "[unk]" }, System.Text.Json.JsonSerializer.Deserialize<string[]>(json));
    }
}
