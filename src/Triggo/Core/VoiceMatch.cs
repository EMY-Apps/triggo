using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Triggo.Core;

/// <summary>
/// Duyulanı sesli komutlarla karşılaştırır. Birebir aynı söylemek gerekmez: "siteye gir" komutu
/// "siteyi aç" ya da "lütfen siteye girer misin" deyince de çalışır. Ama yanlış çalışmasın diye:
/// zıt anlamlar ("aç" ↔ "kapat") asla eşleşmez, komutla ilgisiz uzun konuşmalar elenir,
/// iki komuta birden benzeyen söz hiçbirini çalıştırmaz.
/// </summary>
public static class VoiceMatch
{
    /// <summary>Bir komut: kullanıcının yazdığı söz ve modelin tanıyabildiği kelimelere indirgenmiş hâli.</summary>
    public sealed record Cmd(string Phrase, string Known);

    /// <summary>Karar: eşleşen komut (yoksa null), neden eşleşmediği, benzerlik puanı (0–1).</summary>
    public sealed record Decision(string? Match, string Why, double Score);

    /// <summary>Farklı söyleyişin kabul edilmesi için gereken benzerlik.</summary>
    public const double FlexibleThreshold = 0.65;
    /// <summary>Komut tanıyıcısının bulduğunu serbest tanıyıcı en az bu kadar doğrulamalı.</summary>
    public const double AgreeThreshold = 0.5;
    /// <summary>En iyi iki komut arasında en az bu fark olmalı; yoksa hangisi olduğu belli değildir.</summary>
    public const double Margin = 0.1;

    // ---------------- Dil bilgisi ----------------

    /// <summary>Anlamı değiştirmeyen dolgu kelimeleri (lütfen, bir, şu…). Karşılaştırmada yok sayılır.</summary>
    static readonly Dictionary<string, HashSet<string>> Fillers = new()
    {
        ["tr"] = new()
        {
            "lütfen", "bir", "şu", "bu", "şunu", "bunu", "şuna", "buna", "o", "onu", "hadi", "haydi", "hemen", "şimdi", "artık",
            "ya", "da", "de", "ki", "mi", "mı", "mu", "mü", "misin", "mısın", "musun", "müsün", "miyiz", "mısınız", "misiniz",
            "bana", "benim", "benimle", "için", "ile", "ve", "acaba", "rica", "ederim", "eder", "lazım", "istiyorum", "tamam", "bakalım",
            "biraz", "azıcık", "evet", "şöyle", "böyle",
            // tek başına kalmış ekler: "bluetooth'u" → "bluetooth u"
            "u", "ü", "ı", "i", "a", "e", "yu", "yü", "yı", "yi", "ya", "ye", "nu", "nü", "nı", "ni", "na", "ne", "da", "de", "ta", "te",
            "dan", "den", "tan", "ten", "in", "ın", "un", "ün", "nin", "nın", "nun", "nün",
        },
        ["en"] = new()
        {
            "please", "the", "a", "an", "to", "my", "me", "now", "can", "could", "would", "will", "you", "for", "and", "just",
            "hey", "ok", "okay", "some", "this", "that", "it", "kindly", "s", "yes", "bit", "little",
        },
        ["de"] = new() { "bitte", "den", "die", "das", "der", "ein", "eine", "einen", "mal", "jetzt", "mir", "mein", "meine", "kannst", "du", "doch" },
        ["fr"] = new() { "s", "il", "te", "plaît", "vous", "le", "la", "les", "l", "un", "une", "moi", "mon", "ma", "mes", "maintenant", "peux", "tu" },
        ["es"] = new() { "por", "favor", "el", "la", "los", "las", "un", "una", "me", "mi", "ahora", "puedes" },
    };

    /// <summary>Aynı anlama gelen fiillerin kökleri. Zıt gruplar (aç ↔ kapat) birbirine asla eşlenmez.</summary>
    static readonly Dictionary<string, (string Group, string[] Stems)[]> Groups = new()
    {
        ["tr"] = new[]
        {
            ("on", new[] { "aç", "başlat", "çalıştır", "gir", "git", "gid", "etkinleştir", "aktifleştir", "devreye" }),
            ("play", new[] { "oynat" }),
            ("off", new[] { "kapat", "kapa", "durdur", "sonlandır", "bitir", "kes", "devreden" }),
            ("up", new[] { "artır", "arttır", "yükselt", "büyüt", "fazlalaştır" }),
            ("down", new[] { "azalt", "düşür", "kıs", "küçült" }),
            ("next", new[] { "sonraki", "ileri", "atla" }),
            ("prev", new[] { "önceki", "geri" }),
            ("pause", new[] { "duraklat", "beklet" }),
            ("again", new[] { "yeniden", "tekrar", "baştan" }),
        },
        ["en"] = new[]
        {
            ("on", new[] { "open", "start", "launch", "run", "enter", "go", "on", "enable", "activate" }),
            ("play", new[] { "play" }),
            ("off", new[] { "close", "stop", "quit", "exit", "end", "kill", "off", "disable", "shut" }),
            ("up", new[] { "up", "increase", "raise", "louder", "higher" }),
            ("down", new[] { "down", "decrease", "lower", "quieter", "reduce" }),
            ("next", new[] { "next", "skip", "forward" }),
            ("prev", new[] { "previous", "back" }),
            ("pause", new[] { "pause", "hold" }),
            ("again", new[] { "again", "anew" }),
        },
        ["de"] = new[]
        {
            ("on", new[] { "öffne", "öffnen", "starte", "starten", "an", "ein", "einschalten", "spiele", "abspielen", "zeige" }),
            ("off", new[] { "schließe", "schließen", "stoppe", "stoppen", "aus", "ausschalten", "beende", "beenden" }),
        },
        ["fr"] = new[]
        {
            ("on", new[] { "ouvre", "ouvrir", "lance", "lancer", "démarre", "démarrer", "allume", "allumer", "active", "activer" }),
            ("off", new[] { "ferme", "fermer", "arrête", "arrêter", "éteins", "éteindre", "coupe", "couper", "désactive", "désactiver" }),
        },
        ["es"] = new[]
        {
            ("on", new[] { "abre", "abrir", "inicia", "iniciar", "enciende", "encender", "activa", "activar", "pon", "poner" }),
            ("off", new[] { "cierra", "cerrar", "detén", "detener", "apaga", "apagar", "desactiva", "desactivar", "para", "parar" }),
        },
    };

    static readonly (string, string)[] Opposites = { ("on", "off"), ("up", "down"), ("next", "prev"), ("on", "pause"), ("play", "pause"), ("play", "off") };

    static bool NoSpaces(string lang) => lang is "zh" or "ja";

    static string Lower(string s, string lang) =>
        s.ToLower(lang == "tr" ? CultureInfo.GetCultureInfo("tr-TR") : CultureInfo.InvariantCulture);

    /// <summary>Anlamlı kelimeler: küçük harf, noktalama yok, dolgu kelimeleri atılmış. Hepsi dolguysa hepsi kalır.</summary>
    public static List<string> Content(string text, string lang)
    {
        var s = Regex.Replace(Lower(text, lang), @"[\p{P}\p{S}]", " ");
        var all = s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w != "[unk]" && w != "unk").ToList();
        var fill = Fillers.GetValueOrDefault(lang);
        var content = fill == null ? all : all.Where(w => !fill.Contains(w)).ToList();
        return content.Count > 0 ? content : all;
    }

    /// <summary>Kelime hangi anlam grubunda (aç, kapat…)? Türkçede ekler kökün arkasına gelir: "açar", "kapatır".</summary>
    static string? GroupOf(string word, string lang)
    {
        if (!Groups.TryGetValue(lang, out var groups)) return null;
        foreach (var (g, stems) in groups)
            foreach (var st in stems)
            {
                if (word == st) return g;
                var extra = word.Length - st.Length;
                if (extra <= 0 || !word.StartsWith(st, StringComparison.Ordinal)) continue;
                if (lang == "tr" ? extra <= 5 : st.Length >= 4 && extra <= 3) return g;
            }
        return null;
    }

    static int CommonPrefix(string a, string b)
    {
        var n = Math.Min(a.Length, b.Length);
        var i = 0;
        while (i < n && a[i] == b[i]) i++;
        return i;
    }

    static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(cur[j - 1] + 1, prev[j] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }

    /// <summary>İki kelime ne kadar aynı? Ekleri farklı olsa da kökü aynıysa yüksek ("siteye" ≈ "siteyi" ≈ "sitesine").</summary>
    public static double WordSimilarity(string a, string b, string lang)
    {
        if (a == b) return 1;
        var ga = GroupOf(a, lang);
        var gb = GroupOf(b, lang);
        if (ga != null && ga == gb) return 0.9;
        if (ga != null && gb != null) return 0; // farklı anlam (aç / kapat)
        var p = CommonPrefix(a, b);
        var shorter = Math.Min(a.Length, b.Length);
        if (shorter >= 3 && p == shorter) return 0.88;   // site → siteye
        if (p >= 4 && p >= shorter * 0.6) return 0.85;  // siteye → siteyi, sitesine
        if (shorter >= 5 && 1 - Levenshtein(a, b) / (double)Math.Max(a.Length, b.Length) >= 0.8) return 0.8; // tanıma hatası
        return 0;
    }

    /// <summary>Duyulan, komuttakinin zıt anlamını mı içeriyor? ("bluetooth kapat" ↔ "bluetooth aç")</summary>
    public static bool Contradicts(string heard, string command, string lang)
    {
        var h = Content(heard, lang).Select(w => GroupOf(w, lang)).Where(g => g != null).ToHashSet();
        var c = Content(command, lang).Select(w => GroupOf(w, lang)).Where(g => g != null).ToHashSet();
        foreach (var (x, y) in Opposites)
            if (h.Contains(x) && c.Contains(y) && !c.Contains(x) || h.Contains(y) && c.Contains(x) && !c.Contains(y)) return true;
        return false;
    }

    /// <summary>
    /// Duyulan söz komuta ne kadar benziyor (0–1)? Komutun her kelimesi duyulanda aranır (kapsama);
    /// duyulandaki fazladan kelimeler puanı düşürür, böylece komut kelimeleri geçen uzun bir konuşma komut sayılmaz.
    /// </summary>
    public static double Similarity(string heard, string command, string lang)
    {
        if (NoSpaces(lang)) return CharSimilarity(heard, command, lang);
        var h = Content(heard, lang);
        var c = Content(command, lang);
        if (h.Count == 0 || c.Count == 0) return 0;
        if (Contradicts(heard, command, lang)) return 0;

        double sum = 0;
        var used = new HashSet<int>();
        foreach (var cw in c)
        {
            double best = 0;
            var at = -1;
            for (var j = 0; j < h.Count; j++)
            {
                if (used.Contains(j)) continue;
                var s = WordSimilarity(cw, h[j], lang);
                if (s > best) { best = s; at = j; }
            }
            if (at >= 0) used.Add(at);
            sum += best;
        }
        var coverage = sum / c.Count;
        var precision = used.Count / (double)h.Count;
        return coverage * precision;
    }

    /// <summary>
    /// Duyulanın her kelimesi komut tanıyıcısının bulduğunda da var mı, ve aralarında fiil olmayan en az bir kelime var mı?
    /// (Sadece "aç" duymak yetmez; "siteye" duymak yeter.)
    /// </summary>
    static bool PartOf(string free, string cmd, string lang)
    {
        var f = Content(free, lang);
        var c = Content(cmd, lang);
        if (f.Count == 0 || c.Count == 0) return false;
        return f.All(w => c.Any(x => WordSimilarity(w, x, lang) >= 0.8)) && f.Any(w => GroupOf(w, lang) == null && w.Length >= 3);
    }

    /// <summary>
    /// İki yazı kulağa ne kadar benziyor (0–1)? Tanıyıcılar aynı sesi farklı yazabilir: "kapa" / "kaba", "sesi azalt" / "sizi azaldı".
    /// Dolgu kelimeleri atılıp boşluksuz harf dizileri karşılaştırılır.
    /// </summary>
    public static double SoundsAlike(string a, string b, string lang)
    {
        var x = string.Concat(Content(a, lang));
        var y = string.Concat(Content(b, lang));
        if (x.Length < 4 || y.Length < 4) return x == y && x.Length > 0 ? 1 : 0;
        return 1 - Levenshtein(x, y) / (double)Math.Max(x.Length, y.Length);
    }

    /// <summary>Boşluksuz diller (Çince, Japonca): harf çiftlerinin örtüşmesi.</summary>
    static double CharSimilarity(string heard, string command, string lang)
    {
        static List<string> Bigrams(string s) => s.Length < 2 ? new List<string> { s } : Enumerable.Range(0, s.Length - 1).Select(i => s.Substring(i, 2)).ToList();
        var a = Regex.Replace(Lower(heard, lang), @"[\s\p{P}\p{S}]|\[unk\]", "");
        var b = Regex.Replace(Lower(command, lang), @"[\s\p{P}\p{S}]|\[unk\]", "");
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        var ba = Bigrams(a);
        var bb = Bigrams(b);
        var common = 0;
        var pool = ba.ToList();
        foreach (var g in bb)
        {
            var i = pool.IndexOf(g);
            if (i >= 0) { common++; pool.RemoveAt(i); }
        }
        var coverage = common / (double)bb.Count;
        var precision = common / (double)ba.Count;
        return coverage * Math.Sqrt(precision);
    }

    /// <summary>
    /// Komut tanıyıcısının sözlüğü: komutlar, eş anlamlı fiillerle söylenişleri ("siteye gir" → "siteye git", "siteye aç")
    /// ve aynı kökten kelimeler ("siteyi", "sitesine"), bir de "lütfen" gibi dolgu kelimeleri.
    /// Tanıyıcı sadece bu kelimeleri bildiği için kısık sesle ya da farklı söylenince bile doğru yazar.
    /// </summary>
    public static List<string> Expand(IReadOnlyList<string> phrases, ICollection<string>? vocab, string lang, int max = 400)
    {
        var result = new List<string>();
        var seen = new HashSet<string>();
        void Add(string p)
        {
            p = p.Trim();
            if (p.Length > 0 && result.Count < max && seen.Add(p)) result.Add(p);
        }
        bool Known(string w) => vocab == null || vocab.Contains(w);

        foreach (var p in phrases) Add(p);
        if (NoSpaces(lang)) return result;
        var groups = Groups.GetValueOrDefault(lang) ?? Array.Empty<(string, string[])>();

        foreach (var p in phrases)
        {
            var words = p.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < words.Length; i++)
            {
                var w = words[i];
                var alts = new List<string>();
                var g = GroupOf(w, lang);
                if (g != null)
                    alts.AddRange(groups.Where(x => x.Item1 == g).SelectMany(x => x.Item2).Where(Known));
                else if (vocab != null && w.Length >= 4 && lang == "tr")
                {
                    // Aynı kökten kelimeler: ekler değişir, kök aynı kalır (site → siteye, siteyi, sitesine)
                    var stem = w[..Math.Max(4, w.Length - 2)];
                    alts.AddRange(vocab.Where(v => v.Length <= w.Length + 4 && v.StartsWith(stem, StringComparison.Ordinal))
                                       .OrderBy(v => Math.Abs(v.Length - w.Length)).ThenBy(v => v, StringComparer.Ordinal).Take(12));
                }
                foreach (var alt in alts.Where(a => a != w))
                    Add(string.Join(' ', words.Select((x, j) => j == i ? alt : x)));
            }
        }
        // Dolgu kelimeleri: "lütfen" gibi sözler komut kelimelerine benzetilmeye zorlanmasın
        foreach (var f in Fillers.GetValueOrDefault(lang) ?? new HashSet<string>())
            if (f.Length >= 3 && vocab != null && vocab.Contains(f)) Add(f);
        return result;
    }

    /// <summary>
    /// Bir konuşma için karar verir. İki tanıyıcı dinler:
    /// <paramref name="free"/>: serbest tanıyıcı, gerçekte söyleneni yazar ama kısık / kısa sözlerde yanılabilir;
    /// <paramref name="cmd"/>: komut tanıyıcısı, sadece komut kelimelerini (ve yakın biçimlerini) bilir; çok iyi yakalar
    /// ama ne söylense bir komuta benzetmeye çalışır. Bu yüzden onun bulduğu, serbest tanıyıcı tarafından da doğrulanmalı:
    /// serbest tanıyıcı benzer bir şey duymuş olmalı ya da emin olmadığı kısa bir şey duymuş olmalı.
    /// <paramref name="flexible"/> kapalıysa sadece yazılan cümle (birebir) çalışır.
    /// </summary>
    public static Decision Decide(string free, double freeConf, string cmd, double cmdConf, IReadOnlyList<Cmd> commands, string lang, bool flexible)
    {
        if (commands.Count == 0) return new(null, Loc.S("komut değil", "not a command"), 0);
        var freeWords = free.Trim().Length == 0 ? 0 : Content(free, lang).Count;
        var need = flexible ? FlexibleThreshold : 0.99;

        var scored = commands.Select(c =>
        {
            var text = c.Known.Length > 0 ? c.Known : c.Phrase;
            var sF = Similarity(free, text, lang);
            var sA = cmd.Trim().Length == 0 ? 0 : Similarity(cmd, text, lang);
            var contradicts = freeWords > 0 && Contradicts(free, text, lang);
            // Komut tanıyıcısının bulduğuna güvenilir mi?
            var trusted = cmdConf >= 0.5 && !contradicts && (
                sF >= AgreeThreshold ||                                                                       // serbest tanıyıcı da benzer duydu
                freeWords > 0 && SoundsAlike(free, cmd, lang) >= 0.55 ||                                      // kulağa benzer bir şey duydu ("kaba" / "kapa")
                cmdConf >= 0.9 && PartOf(free, cmd, lang) ||                                                  // komutun bir kısmını net duydu ("siteye")
                freeWords == 0 && cmdConf >= 0.75 ||                                                          // serbest tanıyıcı hiçbir şey çıkaramadı
                cmdConf >= 0.85 && freeConf < 0.7 && freeWords <= Content(text, lang).Count + 1);             // emin olmadığı kısa bir şey duydu
            var score = Math.Max(freeConf >= 0.4 && !contradicts ? sF : 0, trusted ? sA : 0);
            if (!flexible && score < 0.99) score = trusted && sA >= 0.99 ? sA : 0; // birebir: komut tanıyıcısı tam komutu bulmalı
            return (cmd: c, score, sF, sA);
        }).OrderByDescending(x => x.score).ToList();

        var (best, top, _, _) = scored[0];
        var second = scored.Count > 1 ? scored[1].score : 0;
        if (top >= need)
        {
            // Bir komutun tam kendisi söylendiyse ona benzeyen başka komut olsa da o kazanır
            if (top - second < Margin && !(top >= 0.99 && second < top))
                return new(null, Loc.F("“{0}” birden fazla komuta benziyor", "“{0}” matches more than one command", free.Length > 0 ? free : cmd), top);
            return new(best.Phrase, "", top);
        }
        if (freeWords == 0 && cmd.Trim().Length > 0 || freeConf < 0.4 && scored.Max(x => x.sA) >= need)
            return new(null, Loc.S("emin olamadım, daha net söyle", "not sure, say it more clearly"), top);
        return new(null, scored.Max(x => x.sA) >= need ? Loc.S("duyduğum komuta benzemedi", "what I heard didn't match the command") : Loc.S("komut değil", "not a command"), top);
    }
}
