using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Triggo.Native;

namespace Triggo.Core;

/// <summary>
/// Sesli komutlar. Tamamen bu bilgisayarda, internetsiz çalışır (Vosk). Varsayılan kapalıdır:
/// ayar açılmadıkça ve en az bir "Sesli komut söyleyince" makrosu yoksa mikrofona hiç dokunulmaz.
///
/// Hafif çalışma: tanıyıcı sadece senin komutlarından oluşan küçük bir dil bilgisiyle kurulur ve
/// ortam sessizken hiç çalıştırılmaz (basit ses eşiği). Ses hiçbir yere kaydedilmez ya da gönderilmez.
///
/// Ses tanıtma: birkaç cümle okunur, sesin "parmak izi" (x-vektör) çıkarılır ve data\voice'a yazılır.
/// Ayar açıksa komut sadece bu sese yeterince benzeyen bir sesle söylenince çalışır.
/// </summary>
public static class Voice
{
    // ---------------- Dosyalar ----------------

    static string? _dir;
    /// <summary>Ses dosyalarının klasörü (data\voice). Testler başka bir klasör verebilir.</summary>
    public static string Dir { get => _dir ?? Path.Combine(Store.Dir, "voice"); set => _dir = value; }
    static string BinDir => Path.Combine(Dir, "bin");
    const string SpkFolder = "vosk-model-spk-0.4";
    static string SpkDir => Path.Combine(Dir, SpkFolder);
    static string PrintFile => Path.Combine(Dir, "voiceprint.json");

    /// <summary>Ses motoru: nuget.org'daki resmi Vosk paketi. İndirilen dosya bu SHA-512 ile doğrulanır.</summary>
    const string PackUrl = "https://www.nuget.org/api/v2/package/Vosk/0.3.38";
    const string PackSha512 = "cRAjO58eJi+/ghfrEKsssrYORWQ3xGLM+tbTATUbCRduP3Z/p9dK1sxYG8wbB8jyxjkiX5C+qZdydE1NrkmIfw==";
    const int PackMb = 23;
    const string ModelBase = "https://alphacephei.com/vosk/models/";
    const int SpkMb = 13;

    public record ModelInfo(string Lang, string Name, string Folder, int SizeMb);

    /// <summary>Küçük (hafif) modeller; her biri yaklaşık 300 MB bellekle çalışır.</summary>
    public static readonly ModelInfo[] Models =
    {
        new("tr", "Türkçe", "vosk-model-small-tr-0.3", 35),
        new("en", "English", "vosk-model-small-en-us-0.15", 40),
        new("de", "Deutsch", "vosk-model-small-de-0.15", 45),
        new("fr", "Français", "vosk-model-small-fr-0.22", 41),
        new("es", "Español", "vosk-model-small-es-0.42", 39),
        new("it", "Italiano", "vosk-model-small-it-0.22", 48),
        new("pt", "Português", "vosk-model-small-pt-0.3", 31),
        new("nl", "Nederlands", "vosk-model-small-nl-0.22", 39),
        new("ru", "Русский", "vosk-model-small-ru-0.22", 45),
        new("uk", "Українська", "vosk-model-small-uk-v3-nano", 73),
        new("pl", "Polski", "vosk-model-small-pl-0.22", 50),
        new("cs", "Čeština", "vosk-model-small-cs-0.4-rhasspy", 44),
        new("fa", "فارسی", "vosk-model-small-fa-0.42", 53),
        new("hi", "हिन्दी", "vosk-model-small-hi-0.22", 42),
        new("vi", "Tiếng Việt", "vosk-model-small-vn-0.4", 32),
        new("zh", "中文", "vosk-model-small-cn-0.22", 42),
        new("ja", "日本語", "vosk-model-small-ja-0.22", 48),
        new("ko", "한국어", "vosk-model-small-ko-0.22", 82),
        new("kk", "Қазақ тілі", "vosk-model-small-kz-0.42", 58),
        new("uz", "Oʻzbekcha", "vosk-model-small-uz-0.22", 49),
    };

    public static ModelInfo ModelFor(string lang) =>
        Models.FirstOrDefault(m => m.Lang == lang) ?? Models.First(m => m.Lang == "en");

    public static ModelInfo CurrentModel =>
        ModelFor(Store.Settings.VoiceLanguage is { Length: > 0 } l ? l : Models.Any(m => m.Lang == Loc.Lang) ? Loc.Lang : "en");

    public static bool EngineReady => File.Exists(Path.Combine(BinDir, "libvosk.dll"));
    public static bool HasModel(ModelInfo m) => ModelLooksComplete(Path.Combine(Dir, m.Folder));

    /// <summary>Model klasörü kullanılabilir mi? Yeni modellerde am/final.mdl, eskilerde (ör. Türkçe 0.3) kökte final.mdl olur.</summary>
    public static bool ModelLooksComplete(string dir) =>
        File.Exists(Path.Combine(dir, "am", "final.mdl")) || File.Exists(Path.Combine(dir, "final.mdl"));
    public static bool HasSpeakerModel => File.Exists(Path.Combine(SpkDir, "mfcc.conf"));
    public static bool Ready => EngineReady && HasModel(CurrentModel);

    /// <summary>Hazır olmak için indirilecek toplam boyut (MB).</summary>
    public static int DownloadMb(ModelInfo m, bool speaker) =>
        (EngineReady ? 0 : PackMb) + (HasModel(m) ? 0 : m.SizeMb) + (speaker && !HasSpeakerModel ? SpkMb : 0);

    public static long DiskBytes()
    {
        try { return Directory.Exists(Dir) ? new DirectoryInfo(Dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
        catch { return 0; }
    }

    // ---------------- Durum ----------------

    public enum State { Off, Loading, Listening, NoMic, Error }
    public static State Current { get; private set; } = State.Off;
    public static string LastError { get; private set; } = "";
    public static event Action? StateChanged;
    /// <summary>Duyulan ve eşleşen komut (normalize edilmiş söz). Arka plan iş parçacığından gelir.</summary>
    public static event Action<string>? Heard;

    static void SetState(State s, string error = "")
    {
        Current = s;
        LastError = error;
        StateChanged?.Invoke();
    }

    // ---------------- Dinleme ----------------

    static readonly object Gate = new();
    static List<string> _phrases = new();
    static int _version;
    static Thread? _worker;
    static volatile bool _stop;
    static bool _suspended, _monitor;

    /// <summary>Ayarlar sayfası açıkken: mikrofon seviyesi (0–1). Arka plan iş parçacığından gelir.</summary>
    public static event Action<double>? LevelChanged;
    /// <summary>Her konuşmanın sonucu: duyulan metin, eşleşen komut (yoksa null), neden eşleşmediği.</summary>
    public static event Action<string, string?, string>? Recognized;
    /// <summary>Son duyulan (Ayarlar'daki test satırı için).</summary>
    public static string LastHeard { get; private set; } = "";

    /// <summary>Dinlenecek sözleri verir. Boş liste dinlemeyi durdurur ve belleği boşaltır. Sık çağrılabilir: değişiklik yoksa bir şey yapmaz.</summary>
    public static void Configure(IReadOnlyCollection<string> phrases)
    {
        if (Store.ReadOnly) return;
        var list = phrases.Select(Normalize).Where(p => p.Length > 0).Distinct().OrderBy(p => p, StringComparer.Ordinal).ToList();
        lock (Gate) if (!list.SequenceEqual(_phrases)) { _phrases = list; _version++; }
        Apply();
    }

    /// <summary>
    /// Ayarlar sayfası açıkken mikrofonu test için dinler: komut olmasa bile duyduğunu gösterir.
    /// Sadece sesli komutlar açıksa çalışır; sayfa kapanınca kapanır.
    /// </summary>
    public static void SetMonitor(bool on)
    {
        lock (Gate) { if (_monitor == on) return; _monitor = on; _version++; }
        Apply();
    }

    static void Apply()
    {
        if (Store.ReadOnly) return;
        bool want, any;
        lock (Gate)
        {
            any = _phrases.Count > 0 || _monitor;
            want = any && !_suspended && Store.Settings.VoiceEnabled && Ready;
        }
        if (!want)
        {
            StopWorker();
            if (any && !Ready && Store.Settings.VoiceEnabled)
                SetState(State.Error, Loc.S("Ses paketi eksik: Ayarlar'dan sesli komutları kapatıp yeniden aç.", "Voice pack missing: turn voice commands off and on again in Settings."));
            else if (Current != State.Off) SetState(State.Off);
            return;
        }
        lock (Gate)
        {
            if (_worker != null) return;
            _stop = false;
            _worker = new Thread(Worker) { IsBackground = true, Name = "Triggo: ses", Priority = ThreadPriority.BelowNormal };
            _worker.Start();
        }
    }

    /// <summary>Ses tanıtırken dinleme duraklar.</summary>
    static void Suspend(bool on)
    {
        lock (Gate) _suspended = on;
        if (on) StopWorker();
        else Apply();
    }

    static void StopWorker()
    {
        Thread? t;
        lock (Gate) { t = _worker; _worker = null; _stop = true; }
        if (t != null && t != Thread.CurrentThread) t.Join(3000);
    }

    public static void Shutdown() { lock (Gate) _phrases = new(); StopWorker(); }

    /// <summary>
    /// Sesi parça parça dinler: ortam sessizken tanıyıcıyı hiç çalıştırmaz (işlemciyi yormaz),
    /// konuşma başlayınca az önceki parçalarla birlikte tanıyıcıya verir, konuşma bitince sonucu bildirir.
    /// Mikrofon da testler de aynı yolu kullanır; zaman, gelen sesin uzunluğundan hesaplanır.
    /// </summary>
    public sealed class Listener : IDisposable
    {
        /// <summary>Bunun altındaki ses her zaman sessizlik sayılır (RMS). Sessiz mikrofonlar için düşük tutulur.</summary>
        public const double MinLevel = 70;
        const int EndSilenceMs = 700, MaxUtteranceMs = 8000, PrerollChunks = 4;

        // Serbest tanıyıcı gerçekte söyleneni yazar (farklı söyleyişleri anlamak ve yanlış alarmı elemek için);
        // komut tanıyıcısı sadece komut kelimelerini bilir, komutları çok iyi yakalar.
        readonly VoskRecognizer _free;
        readonly VoskRecognizer? _cmd;
        readonly Part _freePart = new(), _cmdPart = new();
        readonly Queue<byte[]> _preroll = new();
        double _noise = 120, _sum;
        int _count;
        bool _speaking;
        long _clock, _lastLoud, _started;

        public double Level { get; private set; }
        public double Threshold => Math.Max(_noise * 2.2, MinLevel);
        public bool Speaking => _speaking;
        /// <summary>Biten her konuşma.</summary>
        public event Action<Utterance>? Utterance;

        /// <param name="grammar">Komutlar (modelin bildiği kelimelerle). Boşsa sadece serbest tanıma çalışır.</param>
        public Listener(VoskModel model, VoskSpkModel? spk, IReadOnlyCollection<string> grammar)
        {
            _free = new VoskRecognizer(model, WaveIn.Rate);
            _free.SetWords(true);
            if (spk != null) _free.SetSpkModel(spk);
            if (grammar.Count > 0)
            {
                _cmd = new VoskRecognizer(model, WaveIn.Rate, GrammarJson(grammar));
                _cmd.SetWords(true);
            }
        }

        public void Feed(byte[] buf, int n)
        {
            _clock += n * 1000L / (WaveIn.Rate * 2);
            var level = WaveIn.Level(buf, n);
            Level = level;
            var loud = level > Threshold;
            if (!_speaking && !loud) _noise = _noise * 0.95 + level * 0.05;
            if (loud) _lastLoud = _clock;

            if (!_speaking)
            {
                _preroll.Enqueue(buf.AsSpan(0, n).ToArray());
                while (_preroll.Count > PrerollChunks) _preroll.Dequeue();
                if (!loud) return;
                _speaking = true;
                _started = _clock;
                _sum = _count = 0;
                foreach (var chunk in _preroll) Accept(chunk, chunk.Length);
                _preroll.Clear();
                return;
            }

            _sum += level;
            _count++;
            Accept(buf, n);
            if (_clock - _lastLoud > EndSilenceMs) Finish();
            else if (_clock - _started > MaxUtteranceMs)
            {
                // 8 saniye hiç durmayan ses konuşma değil, gürültüdür (fan, arka plan sesi): eşiği onun üstüne çıkar
                _noise = Math.Max(_noise, _sum / Math.Max(1, _count) / 2.0);
                Finish();
            }
        }

        void Accept(byte[] buf, int n)
        {
            if (_free.AcceptWaveform(buf, n)) _freePart.Add(_free.Result());
            if (_cmd != null && _cmd.AcceptWaveform(buf, n)) _cmdPart.Add(_cmd.Result());
        }

        /// <summary>Süren konuşmayı bitirir ve sonucunu bildirir.</summary>
        public void Finish()
        {
            if (!_speaking) return;
            _freePart.Add(_free.FinalResult());
            _free.Reset();
            if (_cmd != null) { _cmdPart.Add(_cmd.FinalResult()); _cmd.Reset(); }
            var u = new Utterance(_freePart.Text, _freePart.Confidence, _cmdPart.Text, _cmdPart.Confidence,
                                  _freePart.Speaker, _freePart.Frames, _cmdPart.Unknown || _freePart.Unknown);
            _freePart.Clear();
            _cmdPart.Clear();
            _speaking = false;
            Utterance?.Invoke(u);
        }

        public void Dispose()
        {
            _free.Dispose();
            _cmd?.Dispose();
        }

        /// <summary>Bir konuşmanın parça parça gelen sonuçlarını birleştirir.</summary>
        sealed class Part
        {
            readonly List<string> _texts = new();
            readonly List<double> _confs = new();
            int _frames;
            public float[]? Speaker { get; private set; }
            /// <summary>Ses izinin dayandığı konuşma süresi (10 ms'lik kare). Kısa komutlarda iz daha belirsizdir.</summary>
            public int Frames => _frames;
            public bool Unknown { get; private set; }
            public string Text => string.Join(' ', _texts.Where(t => t.Length > 0));
            public double Confidence => _confs.Count == 0 ? 0 : _confs.Average();

            public void Add(string json)
            {
                if (json.Contains("[unk]")) Unknown = true;
                var r = Parse(json);
                if (r.Text.Length > 0) _texts.Add(r.Text);
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("result", out var words) && words.ValueKind == JsonValueKind.Array)
                        foreach (var w in words.EnumerateArray())
                            if (w.TryGetProperty("word", out var ww) && ww.GetString() != "[unk]")
                                _confs.Add(w.TryGetProperty("conf", out var c) ? c.GetDouble() : 1);
                    var frames = root.TryGetProperty("spk_frames", out var f) ? f.GetInt32() : 0;
                    if (r.Speaker != null && frames >= _frames) { Speaker = r.Speaker; _frames = frames; }
                }
                catch (JsonException) { }
            }

            public void Clear()
            {
                _texts.Clear();
                _confs.Clear();
                _frames = 0;
                Speaker = null;
                Unknown = false;
            }
        }
    }

    /// <summary>Bir konuşma: serbest tanıyıcının duyduğu, komut tanıyıcısının duyduğu, güvenleri ve konuşanın ses izi.</summary>
    public sealed record Utterance(string Free, double FreeConf, string Cmd, double CmdConf, float[]? Speaker, int SpeakerFrames, bool Unknown);

    /// <summary>
    /// Tanıyıcının dil bilgisi: ["söz 1", "söz 2", "[unk]"]. Harfler olduğu gibi yazılmalı: Vosk "\u00e7" gibi
    /// kaçış kodlarını çözmez, o kelimeyi "bilinmiyor" diye sessizce atar (ç, ş, ı, ğ, ü, ö içeren her kelime gider).
    /// </summary>
    public static string GrammarJson(IEnumerable<string> phrases) =>
        "[" + string.Join(", ", phrases.Append("[unk]").Select(p => "\"" + p.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"")) + "]";

    /// <summary>Komutların, modelin bildiği kelimelere indirgenmiş hâli: tanıyıcı bilmediği kelimeyi zaten duyamaz.</summary>
    public sealed record Grammar(IReadOnlyList<string> Phrases, IReadOnlyList<string> Effective, IReadOnlyDictionary<string, List<string>> Owners)
    {
        public static Grammar Build(IReadOnlyList<string> phrases, ICollection<string>? vocab)
        {
            var owners = new Dictionary<string, List<string>>();
            foreach (var p in phrases)
            {
                var eff = Reduce(p, vocab);
                if (eff.Length == 0) continue;
                if (!owners.TryGetValue(eff, out var l)) owners[eff] = l = new List<string>();
                l.Add(p);
            }
            return new Grammar(phrases, owners.Keys.OrderBy(x => x, StringComparer.Ordinal).ToList(), owners);
        }

        /// <summary>Duyulan metin hangi komut? Birden fazla komut aynı kelimelere indiyse karar verilemez (null).</summary>
        public string? Resolve(string heard, out string why)
        {
            why = "";
            var eff = Match(heard, Effective);
            if (eff == null) { why = Loc.S("komut değil", "not a command"); return null; }
            var list = Owners[eff];
            if (list.Count > 1) { why = Loc.F("“{0}” birden fazla komuta benziyor", "“{0}” matches more than one command", eff); return null; }
            return list[0];
        }
    }

    /// <summary>
    /// Sözü modelin bildiği kelimelere indirger. Modelin bilmediği kelime, aynı kökten bildiği en yakın biçimle
    /// değişir ("siteyi" → "siteye"); hiç yoksa atılır. Kelime listesi bilinmiyorsa söz olduğu gibi kalır.
    /// </summary>
    public static string Reduce(string phrase, ICollection<string>? vocab)
    {
        var p = Normalize(phrase);
        return vocab == null ? p : string.Join(' ', p.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => Nearest(w, vocab)).OfType<string>());
    }

    static readonly Dictionary<(int, string), string?> NearestCache = new();

    /// <summary>
    /// Kelimenin modelde bulunan hâli: kendisi ya da aynı kökten en yakın biçimi (sadece sondaki ek farklı:
    /// "siteyi" → "siteye", "kilitle" → "kilitli"). Hiçbiri yoksa null.
    /// </summary>
    public static string? Nearest(string word, ICollection<string> vocab)
    {
        if (vocab.Contains(word)) return word;
        if (word.Length < 4 || !word.All(char.IsLetter)) return null;
        var key = (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(vocab), word);
        lock (NearestCache)
            if (NearestCache.TryGetValue(key, out var cached)) return cached;
        // Kök en az 4 harf ve kelimenin en fazla son 2 harfi değişebilir (siteyi → site, siteye, sitesi; "kilise" olmaz)
        var need = Math.Max(4, word.Length - 2);
        string? best = null;
        int bestPrefix = 0, bestDiff = int.MaxValue;
        foreach (var v in vocab)
        {
            if (v.Length < need || v.Length > word.Length + 4 || v[0] != word[0]) continue;
            var prefix = 0;
            while (prefix < Math.Min(v.Length, word.Length) && v[prefix] == word[prefix]) prefix++;
            if (prefix < need) continue;
            var diff = Math.Abs(v.Length - word.Length);
            if (prefix > bestPrefix || prefix == bestPrefix && (diff < bestDiff || diff == bestDiff && string.CompareOrdinal(v, best) < 0))
                (best, bestPrefix, bestDiff) = (v, prefix, diff);
        }
        lock (NearestCache) NearestCache[key] = best;
        return best;
    }

    /// <summary>
    /// Dinleyici iş parçacığı. Model bir kez yüklenir; mikrofon koparsa, yanıt vermezse ya da hata olursa
    /// birkaç saniye sonra kendiliğinden yeniden dener (2 sn'den başlayıp en fazla 30 sn arayla).
    /// </summary>
    static void Worker()
    {
        VoskModel? model = null;
        VoskSpkModel? spk = null;
        try
        {
            SetState(State.Loading);
            EnsureNative();
            var dir = Path.Combine(Dir, CurrentModel.Folder);
            model = new VoskModel(dir);
            var vocab = Vocabulary(dir);
            var print = LoadPrint();
            var verify = print != null && Store.Settings.VoiceOnlyMe && HasSpeakerModel;
            if (verify) spk = new VoskSpkModel(SpkDir);

            var wait = 2000;
            while (!_stop)
            {
                var heardSomething = Listen(model, spk, vocab, print, verify);
                if (_stop) break;
                if (heardSomething) wait = 2000;
                for (var t = 0; t < wait && !_stop; t += 100) Thread.Sleep(100);
                wait = Math.Min(wait * 2, 30000);
            }
            SetState(State.Off);
        }
        catch (Exception ex)
        {
            Store.Log("Ses: " + ex);
            SetState(State.Error, ex.Message);
        }
        finally
        {
            spk?.Dispose();
            model?.Dispose();
            if (_monitor) LevelChanged?.Invoke(0);
        }
    }

    /// <summary>Mikrofonu açıp dinler; durdurulunca, mikrofon kopunca ya da hata olunca döner. Ses geldiyse true.</summary>
    static bool Listen(VoskModel model, VoskSpkModel? spk, HashSet<string>? vocab, VoicePrint? print, bool verify)
    {
        Listener? listener = null;
        WaveIn? mic = null;
        var gotSound = false;
        try
        {
            if (!WaveIn.HasDevice) { SetState(State.NoMic, Loc.S("Mikrofon bulunamadı. Takınca kendiliğinden dinlemeye başlar.", "No microphone found. Listening starts by itself once one is connected.")); return false; }
            try { mic = new WaveIn(WaveIn.Find(Store.Settings.VoiceMic)); }
            catch (Exception ex)
            {
                SetState(State.NoMic, Loc.S("Mikrofon açılamadı. Windows Ayarları › Gizlilik › Mikrofon'dan masaüstü uygulamalarına izin ver.",
                                            "Couldn't open the microphone. Allow desktop apps in Windows Settings › Privacy › Microphone.") + $" ({ex.Message})");
                return false;
            }
            SetState(State.Listening);

            var buf = new byte[mic.ChunkBytes];
            var built = -1;
            long silentMs = 0, lastLevelEvent = 0, lastData = Environment.TickCount64;
            var monitor = false;

            while (!_stop)
            {
                if (built != _version)
                {
                    List<string> phrases;
                    lock (Gate) { phrases = _phrases.ToList(); built = _version; monitor = _monitor; }
                    listener?.Dispose();
                    var grammar = Grammar.Build(phrases, vocab);
                    var cmds = phrases.Select(p => new VoiceMatch.Cmd(p, Reduce(p, vocab))).ToList();
                    foreach (var p in phrases.Where(p => Reduce(p, vocab) != Normalize(p)))
                    {
                        var unknown = UnknownWords(p, vocab);
                        Store.Log(unknown.Count > 0
                            ? $"Ses: “{p}” → model bu kelimeleri tanımıyor: {string.Join(", ", unknown)}"
                            : $"Ses: “{p}” → “{Reduce(p, vocab)}” olarak dinleniyor (model bu biçimi biliyor)");
                    }
                    Store.Log($"Ses: dinliyor ({phrases.Count} komut, mikrofon: {(Store.Settings.VoiceMic.Length > 0 ? Store.Settings.VoiceMic : "varsayılan")})");
                    listener = new Listener(model, spk, VoiceMatch.Expand(grammar.Effective, vocab, CurrentModel.Lang));
                    listener.Utterance += u => Handle(u, cmds, print, verify);
                }

                var n = mic.Read(buf, 500);
                if (n == 0)
                {
                    // Mikrofon çıkarıldıysa ses parçası hiç gelmez: kapatıp yeniden açmayı dene
                    if (Environment.TickCount64 - lastData > 5000) throw new IOException(Loc.S("Mikrofon yanıt vermiyor", "The microphone stopped responding"));
                    continue;
                }
                lastData = Environment.TickCount64;
                listener!.Feed(buf, n);

                // Windows mikrofon iznini kapatınca hata vermez, sadece tamamen sessiz ses gönderir
                if (listener.Level == 0)
                {
                    silentMs += n * 1000L / (WaveIn.Rate * 2);
                    if (silentMs >= 3000 && Current == State.Listening)
                        SetState(State.NoMic, Loc.S("Mikrofondan hiç ses gelmiyor: mikrofon sessizde olabilir ya da Windows Ayarları › Gizlilik › Mikrofon'da masaüstü uygulamalarına izin kapalı olabilir. Ayrıntılardan başka bir mikrofon da seçebilirsin.",
                                                    "No sound from the microphone: it may be muted, or desktop apps may be blocked in Windows Settings › Privacy › Microphone. You can also pick another microphone under More."));
                }
                else
                {
                    gotSound = true;
                    silentMs = 0;
                    if (Current == State.NoMic) SetState(State.Listening);
                }

                if (monitor && Environment.TickCount64 - lastLevelEvent > 90)
                {
                    lastLevelEvent = Environment.TickCount64;
                    LevelChanged?.Invoke(Math.Min(1, Math.Sqrt(listener.Level / 4000)));
                }
            }
            listener?.Finish();
            return gotSound;
        }
        catch (Exception ex)
        {
            Store.Log("Ses: dinleme durdu, yeniden denenecek: " + ex.Message);
            SetState(State.NoMic, Loc.F("Dinleme durdu ({0}); birkaç saniye içinde yeniden denenecek.", "Listening stopped ({0}); retrying in a few seconds.", ex.Message));
            return gotSound;
        }
        finally
        {
            mic?.Dispose();
            listener?.Dispose();
            if (_monitor) LevelChanged?.Invoke(0);
        }
    }

    static void Handle(Utterance u, IReadOnlyList<VoiceMatch.Cmd> cmds, VoicePrint? print, bool verify)
    {
        var shown = u.Free.Length > 0 ? u.Free : u.Cmd;
        if (shown.Length == 0)
        {
            if (u.Unknown) Report("…", null, Loc.S("anlaşılmadı", "not understood"));
            return;
        }
        var d = VoiceMatch.Decide(u.Free, u.FreeConf, u.Cmd, u.CmdConf, cmds, CurrentModel.Lang, Store.Settings.VoiceFlexible);
        if (d.Match == null) { Report(shown, null, d.Why); return; }
        if (verify)
        {
            if (u.Speaker == null || print == null)
            {
                Store.Log("Ses: konuşan doğrulanamadı (çok kısa)");
                Report(shown, null, Loc.S("sesini doğrulayamadım (çok kısa)", "couldn't verify your voice (too short)"));
                return;
            }
            var dist = CosineDistance(u.Speaker, print.Vector);
            var limit = SpeakerLimit(print, u.SpeakerFrames);
            if (dist > limit)
            {
                Store.Log($"Ses: “{d.Match}” başka bir sesle söylendi ({dist:0.00} > {limit:0.00}, {u.SpeakerFrames / 100.0:0.0} sn)");
                Report(shown, null, Loc.S("senin sesine benzemedi", "didn't sound like you"));
                return;
            }
        }
        Store.Log($"Ses: komut “{d.Match}” ({d.Score:0.00})" + (verify && u.Speaker != null && print != null ? $" · ses izi {CosineDistance(u.Speaker, print.Vector):0.00}/{SpeakerLimit(print, u.SpeakerFrames):0.00}" : ""));
        Report(shown, d.Match, "");
        Heard?.Invoke(d.Match);
    }

    static void Report(string text, string? match, string why)
    {
        LastHeard = text;
        Recognized?.Invoke(text, match, why);
    }

    // ---------------- Kelime listesi ----------------

    static readonly Dictionary<string, HashSet<string>?> VocabCache = new();

    /// <summary>
    /// Modelin tanıdığı kelimeler. Ya words.txt dosyasından ya da grafik dosyasının (Gr.fst) içine gömülü
    /// sembol tablosundan okunur. Bulunamazsa null: o zaman kelimeler süzülmez.
    /// </summary>
    public static HashSet<string>? Vocabulary(string modelDir)
    {
        lock (VocabCache)
        {
            if (VocabCache.TryGetValue(modelDir, out var cached)) return cached;
            HashSet<string>? words = null;
            try
            {
                foreach (var f in new[] { "words.txt", Path.Combine("graph", "words.txt") })
                {
                    var path = Path.Combine(modelDir, f);
                    if (!File.Exists(path)) continue;
                    words = File.ReadLines(path).Select(l => l.Split(' ')[0]).Where(w => w.Length > 0).ToHashSet();
                    break;
                }
                if (words == null)
                    foreach (var f in new[] { "Gr.fst", Path.Combine("graph", "Gr.fst"), Path.Combine("graph", "HCLG.fst") })
                    {
                        var path = Path.Combine(modelDir, f);
                        if (File.Exists(path) && ReadSymbolTable(path) is { Count: > 100 } w) { words = w; break; }
                    }
            }
            catch (Exception ex) { Store.Log("Ses: kelime listesi okunamadı: " + ex.Message); }
            return VocabCache[modelDir] = words;
        }
    }

    /// <summary>OpenFST sembol tablosunu bulur: sihirli sayı, ad ("...words.txt"), sonra (kelime, numara) çiftleri.</summary>
    static HashSet<string>? ReadSymbolTable(string fst)
    {
        const int Magic = 0x7EB2FB74; // OpenFST SymbolTable
        using var fs = File.OpenRead(fst);
        var len = (int)Math.Min(fs.Length, 64L << 20);
        var data = new byte[len];
        fs.ReadExactly(data, 0, len);
        var magic = BitConverter.GetBytes(Magic);
        for (var i = data.AsSpan().IndexOf(magic); i >= 0;)
        {
            try
            {
                var p = i + 4;
                var nameLen = BitConverter.ToInt32(data, p); p += 4;
                if (nameLen is > 0 and < 512)
                {
                    var name = Encoding.UTF8.GetString(data, p, nameLen); p += nameLen;
                    p += 8; // available key
                    var size = BitConverter.ToInt64(data, p); p += 8;
                    if (name.EndsWith("words.txt", StringComparison.Ordinal) && size is > 0 and < 5_000_000)
                    {
                        var words = new HashSet<string>((int)size);
                        for (long k = 0; k < size; k++)
                        {
                            var wl = BitConverter.ToInt32(data, p); p += 4;
                            words.Add(Encoding.UTF8.GetString(data, p, wl)); p += wl + 8;
                        }
                        return words;
                    }
                }
            }
            catch (ArgumentException) { }
            var next = data.AsSpan(i + 4).IndexOf(magic);
            i = next < 0 ? -1 : i + 4 + next;
        }
        return null;
    }

    /// <summary>Sözde modelin tanımadığı kelimeler (kelime listesi yoksa ya da model inmemişse boş).</summary>
    public static IReadOnlyList<string> UnknownWords(string phrase, ICollection<string>? vocab = null)
    {
        vocab ??= HasModel(CurrentModel) ? Vocabulary(Path.Combine(Dir, CurrentModel.Folder)) : null;
        if (vocab == null) return Array.Empty<string>();
        // Yakın bir biçimi olan kelime sorun değil ("siteyi" → "siteye"); sadece hiç duyulamayacak olanlar
        return Normalize(phrase).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => Nearest(w, vocab) == null).Distinct().ToList();
    }

    /// <summary>
    /// Bir ses kaydını (16 kHz, mono, 16 bit) mikrofon yerine dinleyiciye verir ve tanınan komutları döndürür.
    /// Ses tanıtma doğrulaması yapılmaz. Testler ve sorun giderme için.
    /// </summary>
    public static List<(string heard, string? match, string why)> Simulate(byte[] pcm, IReadOnlyList<string> phrases, ModelInfo? info = null, bool flexible = true)
    {
        EnsureNative();
        var m = info ?? CurrentModel;
        var dir = Path.Combine(Dir, m.Folder);
        using var model = new VoskModel(dir);
        var vocab = Vocabulary(dir);
        var list = phrases.Select(Normalize).Distinct().ToList();
        var grammar = Grammar.Build(list, vocab);
        var cmds = list.Select(p => new VoiceMatch.Cmd(p, Reduce(p, vocab))).ToList();
        using var listener = new Listener(model, null, VoiceMatch.Expand(grammar.Effective, vocab, m.Lang));
        var results = new List<(string, string?, string)>();
        listener.Utterance += u =>
        {
            var shown = u.Free.Length > 0 ? u.Free : u.Cmd;
            if (shown.Length == 0) return;
            var d = VoiceMatch.Decide(u.Free, u.FreeConf, u.Cmd, u.CmdConf, cmds, m.Lang, flexible);
            results.Add((shown, d.Match, d.Why + $" [komut: “{u.Cmd}” {u.CmdConf:0.00}, serbest {u.FreeConf:0.00}, puan {d.Score:0.00}]"));
        };
        var chunk = WaveIn.Rate * 2 / 10;
        for (var i = 0; i < pcm.Length; i += chunk)
        {
            var n = Math.Min(chunk, pcm.Length - i);
            listener.Feed(pcm[i..(i + n)], n);
        }
        listener.Finish();
        return results;
    }

    /// <summary>
    /// Konuşanın ses izine izin verilen en büyük uzaklık. İz uzun cümlelerden çıkarılır; 1 saniyelik bir komutun izi
    /// çok daha belirsizdir (ölçüm: aynı ses uzun cümlede 0,13–0,20, kısa komutta 0,38–0,71). Bu yüzden kısa konuşmada
    /// sınır genişler, 3 saniyeden uzunda kayıttaki sınıra iner.
    /// </summary>
    static double SpeakerLimit(VoicePrint print, int frames)
    {
        var shortBonus = frames <= 100 ? 0.3 : frames >= 300 ? 0 : 0.3 * (300 - frames) / 200.0;
        return print.Threshold + StrictnessOffset + shortBonus;
    }

    /// <summary>Ayrıntılı ayar: ses eşleşmesi ne kadar sıkı olsun.</summary>
    static double StrictnessOffset => Store.Settings.VoiceStrictness switch { "loose" => 0.08, "strict" => -0.07, _ => 0 };

    // ---------------- Yardımcılar (test edilebilir) ----------------

    public record Recognition(string Text, double Confidence, float[]? Speaker);

    /// <summary>Vosk sonucunu okur: metin ([unk] çıkarılmış), ortalama güven ve konuşan vektörü.</summary>
    public static Recognition Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var text = root.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";
            text = Normalize(text.Replace("[unk]", " "));
            double conf = 1;
            if (root.TryGetProperty("result", out var words) && words.ValueKind == JsonValueKind.Array && words.GetArrayLength() > 0)
            {
                var cs = words.EnumerateArray()
                    .Where(w => w.TryGetProperty("word", out var ww) && ww.GetString() != "[unk]")
                    .Select(w => w.TryGetProperty("conf", out var c) ? c.GetDouble() : 1).ToList();
                if (cs.Count > 0) conf = cs.Average();
            }
            float[]? spk = null;
            if (root.TryGetProperty("spk", out var v) && v.ValueKind == JsonValueKind.Array)
                spk = v.EnumerateArray().Select(x => (float)x.GetDouble()).ToArray();
            return new Recognition(text, conf, spk);
        }
        catch { return new Recognition("", 0, null); }
    }

    /// <summary>Duyulan metin bir komuta denk geliyor mu? (Boşluklar Çince / Japonca için yok sayılır.)</summary>
    public static string? Match(string heard, IEnumerable<string> phrases)
    {
        heard = Normalize(heard);
        if (heard.Length == 0) return null;
        var compact = heard.Replace(" ", "");
        foreach (var p in phrases)
            if (p == heard || p.Replace(" ", "") == compact) return p;
        return null;
    }

    /// <summary>Küçük harf, noktalama yok, tek boşluk. Türkçe I/ı doğru çevrilir.</summary>
    public static string Normalize(string s)
    {
        var culture = CurrentModel.Lang == "tr" || Loc.Lang == "tr" ? CultureInfo.GetCultureInfo("tr-TR") : CultureInfo.InvariantCulture;
        s = s.ToLower(culture);
        s = Regex.Replace(s, @"[\p{P}\p{S}]", " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }

    public static double CosineDistance(float[] a, float[] b)
    {
        if (a.Length != b.Length || a.Length == 0) return 2;
        double dot = 0, na = 0, nb = 0;
        for (var i = 0; i < a.Length; i++) { dot += a[i] * b[i]; na += a[i] * a[i]; nb += b[i] * b[i]; }
        return na == 0 || nb == 0 ? 2 : 1 - dot / Math.Sqrt(na) / Math.Sqrt(nb);
    }

    // ---------------- Ses tanıtma ----------------

    public class VoicePrint
    {
        public float[] Vector { get; set; } = Array.Empty<float>();
        public double Threshold { get; set; } = 0.6;
        public DateTime Created { get; set; } = DateTime.Now;
    }

    public static bool Enrolled => File.Exists(PrintFile);

    static VoicePrint? LoadPrint()
    {
        try { return File.Exists(PrintFile) ? JsonSerializer.Deserialize<VoicePrint>(File.ReadAllText(PrintFile)) : null; }
        catch { return null; }
    }

    public static void Forget()
    {
        try { File.Delete(PrintFile); } catch { }
        App_Rebuild();
    }

    /// <summary>Örneklerden ses parmak izini ve eşleşme sınırını hesaplar.</summary>
    public static VoicePrint BuildPrint(IReadOnlyList<float[]> samples)
    {
        var dim = samples[0].Length;
        var mean = new float[dim];
        foreach (var s in samples)
        {
            var norm = Math.Sqrt(s.Sum(x => (double)x * x));
            for (var i = 0; i < dim; i++) mean[i] += (float)(s[i] / Math.Max(norm, 1e-9));
        }
        for (var i = 0; i < dim; i++) mean[i] /= samples.Count;
        // Kısa komutlar uzun cümlelerden daha "gürültülü" bir iz verir: sınıra pay bırak
        var spread = samples.Max(s => CosineDistance(s, mean));
        return new VoicePrint { Vector = mean, Threshold = Math.Clamp(spread * 1.6 + 0.18, 0.45, 0.72) };
    }

    /// <summary>
    /// Bir cümleyi kaydeder ve konuşanın vektörünü döndürür. <paramref name="tick"/>: (ses seviyesi 0–1, ilerleme 0–1).
    /// </summary>
    public static float[]? RecordSample(int seconds, Action<double, double> tick, CancellationToken ct)
    {
        Suspend(true);
        VoskModel? model = null;
        VoskSpkModel? spk = null;
        VoskRecognizer? rec = null;
        try
        {
            EnsureNative();
            model = new VoskModel(Path.Combine(Dir, CurrentModel.Folder));
            spk = new VoskSpkModel(SpkDir);
            rec = new VoskRecognizer(model, WaveIn.Rate, spk);
            using var mic = new WaveIn(WaveIn.Find(Store.Settings.VoiceMic));
            var buf = new byte[mic.ChunkBytes];
            var vectors = new List<(float[] v, int frames)>();
            void Take(string json)
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.TryGetProperty("spk", out var v) && v.ValueKind == JsonValueKind.Array)
                {
                    var frames = doc.RootElement.TryGetProperty("spk_frames", out var f) ? f.GetInt32() : 1;
                    vectors.Add((v.EnumerateArray().Select(x => (float)x.GetDouble()).ToArray(), frames));
                }
            }
            var total = seconds * 10;
            for (var i = 0; i < total; i++)
            {
                ct.ThrowIfCancellationRequested();
                var n = mic.Read(buf, 1000);
                if (n == 0) continue;
                tick(Math.Min(1, WaveIn.Level(buf, n) / 6000), (i + 1) / (double)total);
                if (rec.AcceptWaveform(buf, n)) Take(rec.Result());
            }
            Take(rec.FinalResult());
            if (vectors.Count == 0) return null;
            // Konuşma parçalarının ağırlıklı ortalaması
            var dim = vectors[0].v.Length;
            var sum = new float[dim];
            var weight = 0;
            foreach (var (v, frames) in vectors.Where(x => x.v.Length == dim))
            {
                for (var i = 0; i < dim; i++) sum[i] += v[i] * frames;
                weight += frames;
            }
            if (weight < 120) return null; // çok az konuşma (~1 sn)
            for (var i = 0; i < dim; i++) sum[i] /= weight;
            return sum;
        }
        finally
        {
            rec?.Dispose();
            spk?.Dispose();
            model?.Dispose();
            Suspend(false);
        }
    }

    public static void SavePrint(VoicePrint print)
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(PrintFile, JsonSerializer.Serialize(print));
        App_Rebuild();
    }

    /// <summary>Ayar değişince dinleyiciyi yeniden kur (TriggerHost Configure'u çağırır).</summary>
    static void App_Rebuild()
    {
        StopWorker();
        Rebuilt?.Invoke();
    }

    /// <summary>Dinleyici yeniden kurulmalı (ör. ses tanıtıldı): uygulama tetikleyicileri yeniden kurar.</summary>
    public static event Action? Rebuilt;

    // ---------------- Yerel kütüphane ----------------

    static bool _native;

    static void EnsureNative()
    {
        if (_native) return;
        lock (Gate)
        {
            if (_native) return;
            foreach (var dep in new[] { "libwinpthread-1.dll", "libgcc_s_seh-1.dll", "libstdc++-6.dll" })
                NativeLibrary.Load(Path.Combine(BinDir, dep));
            var vosk = NativeLibrary.Load(Path.Combine(BinDir, "libvosk.dll"));
            NativeLibrary.SetDllImportResolver(typeof(VoskModel).Assembly,
                (name, _, _) => name.Contains("vosk", StringComparison.OrdinalIgnoreCase) ? vosk : IntPtr.Zero);
            VoskRecognizer.SetLogLevel(-1);
            _native = true;
        }
    }

    // ---------------- İndirme ----------------

    /// <summary>Eksik parçaları indirir: ses motoru (bir kez), dil modeli, gerekirse ses tanıtma modeli. progress: (açıklama, 0–1).</summary>
    public static async Task Download(ModelInfo m, bool speaker, Action<string, double> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Dir);
        using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Triggo");

        if (!EngineReady)
        {
            var tmp = Path.Combine(Dir, "vosk.nupkg.part");
            await Fetch(http, PackUrl, tmp, p => progress(Loc.S("Ses motoru indiriliyor", "Downloading the voice engine"), p), ct);
            string hash;
            using (var fs = File.OpenRead(tmp)) hash = Convert.ToBase64String(await SHA512.HashDataAsync(fs, ct));
            if (hash != PackSha512)
            {
                File.Delete(tmp);
                throw new InvalidOperationException(Loc.S("İndirilen ses motoru doğrulanamadı (dosya değişmiş). Güvenlik için kullanılmadı.", "The downloaded voice engine failed verification and was not used."));
            }
            Directory.CreateDirectory(BinDir);
            using (var zip = ZipFile.OpenRead(tmp))
                foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("build/lib/win-x64/", StringComparison.Ordinal) && e.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
                    e.ExtractToFile(Path.Combine(BinDir, e.Name), true);
            File.Delete(tmp);
        }

        if (!HasModel(m))
            await FetchZip(http, ModelBase + m.Folder + ".zip", m.Folder,
                p => progress(Loc.F("{0} dil modeli indiriliyor", "Downloading the {0} model", m.Name), p), ct);

        if (speaker && !HasSpeakerModel)
            await FetchZip(http, ModelBase + SpkFolder + ".zip", SpkFolder,
                p => progress(Loc.S("Ses tanıtma modeli indiriliyor", "Downloading the speaker model"), p), ct);
        progress(Loc.S("Hazır", "Ready"), 1);
    }

    static async Task FetchZip(HttpClient http, string url, string folder, Action<double> progress, CancellationToken ct)
    {
        var tmp = Path.Combine(Dir, folder + ".zip.part");
        await Fetch(http, url, tmp, progress, ct);
        var staging = Path.Combine(Dir, "_acilis");
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
        ZipFile.ExtractToDirectory(tmp, staging); // dışarı taşan yolları reddeder
        File.Delete(tmp);
        var src = Directory.Exists(Path.Combine(staging, folder)) ? Path.Combine(staging, folder) : staging;
        var dest = Path.Combine(Dir, folder);
        if (Directory.Exists(dest)) Directory.Delete(dest, true);
        Directory.Move(src, dest);
        if (Directory.Exists(staging)) Directory.Delete(staging, true);
    }

    static async Task Fetch(HttpClient http, string url, string file, Action<double> progress, CancellationToken ct)
    {
        using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        var total = res.Content.Headers.ContentLength ?? 0;
        await using var src = await res.Content.ReadAsStreamAsync(ct);
        await using (var dst = File.Create(file))
        {
            var buf = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress(done / (double)total);
            }
        }
    }

    /// <summary>Tüm ses dosyalarını (motor, modeller, ses izi) siler.</summary>
    public static void DeleteAll()
    {
        Shutdown();
        try { if (Directory.Exists(Dir)) Directory.Delete(Dir, true); } catch (Exception ex) { Store.Log("Ses dosyaları silinemedi: " + ex.Message); }
    }
}
