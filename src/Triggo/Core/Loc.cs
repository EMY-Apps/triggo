using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Windows.Markup;

namespace Triggo.Core;

/// <summary>
/// Çok dilli metin sistemi. Kodda her metin Türkçe ve İngilizce yazılır: S("Kaydet", "Save").
/// Diğer diller Lang\&lt;kod&gt;.json dosyalarından gelir: anahtar İngilizce metin, değer çevirisi.
/// Çevirisi olmayan metin İngilizce görünür; böylece yarım bir çeviri bile uygulamayı bozmaz.
///
/// Yeni dil eklemek / çeviriyi düzeltmek için: tools\i18n.py ile şablonu üret, Lang\&lt;kod&gt;.json'u doldur.
/// Exe'nin yanındaki lang\&lt;kod&gt;.json (varsa) gömülü çevirinin yerine geçer: derlemeden deneyebilirsin.
/// </summary>
public static class Loc
{
    /// <summary>Arayüz dili kodu: "tr", "en", "de", "zh-CN"…</summary>
    public static string Lang { get; private set; } = "tr";
    /// <summary>Türkçe dışındaki her dil İngilizce metni temel alır.</summary>
    public static bool En => Lang != "tr";
    /// <summary>Sağdan sola yazılan dil (Arapça, Farsça, İbranice, Urduca…).</summary>
    public static bool Rtl { get; private set; }
    public static CultureInfo Culture { get; private set; } = CultureInfo.GetCultureInfo("tr-TR");

    static Dictionary<string, string>? _table;

    public static void SetLanguage(string code)
    {
        var info = Languages.Find(code) ?? Languages.Find("en")!;
        Lang = info.Code;
        Rtl = info.Rtl;
        try { Culture = CultureInfo.GetCultureInfo(info.Code); } catch { Culture = CultureInfo.InvariantCulture; }
        _table = Lang is "tr" or "en" ? null : LoadTable(Lang);
        // Çevirisi henüz olmayan sağdan sola dilde metin İngilizce kalır; o zaman düzeni ters çevirme
        if (Rtl && (_table == null || _table.Count < 50)) Rtl = false;
    }

    public static string S(string tr, string en)
    {
        if (Lang == "tr") return tr;
        return _table != null && _table.TryGetValue(en, out var t) && t.Length > 0 ? t : en;
    }

    /// <summary>Değişkenli metin: F("{0} makro açık", "{0} macros on", n). Çeviride yer tutucu bozuksa İngilizceye düşer.</summary>
    public static string F(string tr, string en, params object?[] args)
    {
        var fmt = S(tr, en);
        try { return string.Format(Culture, fmt, args); }
        catch (FormatException) { return string.Format(Culture, Lang == "tr" ? tr : en, args); }
    }

    /// <summary>"Türkçe|English" çifti (XAML ve kısa metinler için).</summary>
    public static string Pick(string pair)
    {
        var i = pair.IndexOf('|');
        return i < 0 ? pair : S(pair[..i], pair[(i + 1)..]);
    }

    /// <summary>Pazartesiden başlayan kısa gün adları.</summary>
    public static string[] DayNames()
    {
        if (Lang == "tr") return new[] { "Pzt", "Sal", "Çar", "Per", "Cum", "Cmt", "Paz" };
        if (Lang == "en") return new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
        try
        {
            var d = Culture.DateTimeFormat.AbbreviatedDayNames; // Pazar'dan başlar
            if (d.Length == 7 && d.All(x => x.Length > 0)) return new[] { d[1], d[2], d[3], d[4], d[5], d[6], d[0] };
        }
        catch { }
        return new[] { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
    }

    /// <summary>Bir dilin çeviri tablosu: önce exe'nin yanındaki lang klasörü, yoksa exe'ye gömülü olan.</summary>
    public static Dictionary<string, string>? LoadTable(string code)
    {
        try
        {
            var file = Path.Combine(AppContext.BaseDirectory, "lang", code + ".json");
            string? json = File.Exists(file) ? File.ReadAllText(file) : null;
            if (json == null)
            {
                using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream($"lang.{code}.json");
                if (s == null) return null;
                using var r = new StreamReader(s);
                json = r.ReadToEnd();
            }
            return JsonSerializer.Deserialize<Dictionary<string, string>>(json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (Exception ex)
        {
            Store.Log($"Dil dosyası okunamadı ({code}): {ex.Message}");
            return null;
        }
    }

    /// <summary>Gömülü çevirisi olan diller ve çeviri oranı (ayarlarda gösterilir).</summary>
    public static double Coverage(string code)
    {
        if (code is "tr" or "en") return 1;
        var t = LoadTable(code);
        var total = Math.Max(1, Keys.Value.Count);
        return t == null ? 0 : Math.Min(1, t.Count(kv => kv.Value.Length > 0 && Keys.Value.Contains(kv.Key)) / (double)total);
    }

    /// <summary>Kaynak metinlerin listesi (Lang\_keys.json, araç tarafından üretilir).</summary>
    static readonly Lazy<HashSet<string>> Keys = new(() =>
    {
        try
        {
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("lang._keys.json");
            if (s == null) return new HashSet<string>();
            return JsonSerializer.Deserialize<List<string>>(s)?.ToHashSet() ?? new HashSet<string>();
        }
        catch { return new HashSet<string>(); }
    });
}

/// <summary>Seçilebilen arayüz dilleri: kod, kendi dilindeki adı, İngilizce adı, sağdan sola mı.</summary>
public static class Languages
{
    public record Info(string Code, string Native, string English, bool Rtl = false);

    public static Info? Find(string code) => All.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));

    public static readonly Info[] All =
    {
        new("tr", "Türkçe", "Turkish"),
        new("en", "English", "English"),
        new("de", "Deutsch", "German"),
        new("fr", "Français", "French"),
        new("es", "Español", "Spanish"),
        new("it", "Italiano", "Italian"),
        new("pt", "Português", "Portuguese"),
        new("pt-BR", "Português (Brasil)", "Portuguese (Brazil)"),
        new("nl", "Nederlands", "Dutch"),
        new("pl", "Polski", "Polish"),
        new("ru", "Русский", "Russian"),
        new("uk", "Українська", "Ukrainian"),
        new("ar", "العربية", "Arabic", true),
        new("fa", "فارسی", "Persian", true),
        new("he", "עברית", "Hebrew", true),
        new("ur", "اردو", "Urdu", true),
        new("hi", "हिन्दी", "Hindi"),
        new("bn", "বাংলা", "Bengali"),
        new("pa", "ਪੰਜਾਬੀ", "Punjabi"),
        new("gu", "ગુજરાતી", "Gujarati"),
        new("mr", "मराठी", "Marathi"),
        new("ta", "தமிழ்", "Tamil"),
        new("te", "తెలుగు", "Telugu"),
        new("kn", "ಕನ್ನಡ", "Kannada"),
        new("ml", "മലയാളം", "Malayalam"),
        new("ne", "नेपाली", "Nepali"),
        new("si", "සිංහල", "Sinhala"),
        new("zh-CN", "简体中文", "Chinese (Simplified)"),
        new("zh-TW", "繁體中文", "Chinese (Traditional)"),
        new("ja", "日本語", "Japanese"),
        new("ko", "한국어", "Korean"),
        new("vi", "Tiếng Việt", "Vietnamese"),
        new("th", "ไทย", "Thai"),
        new("id", "Bahasa Indonesia", "Indonesian"),
        new("ms", "Bahasa Melayu", "Malay"),
        new("fil", "Filipino", "Filipino"),
        new("km", "ខ្មែរ", "Khmer"),
        new("lo", "ລາວ", "Lao"),
        new("my", "မြန်မာ", "Burmese"),
        new("mn", "Монгол", "Mongolian"),
        new("kk", "Қазақ тілі", "Kazakh"),
        new("uz", "Oʻzbekcha", "Uzbek"),
        new("ky", "Кыргызча", "Kyrgyz"),
        new("tk", "Türkmençe", "Turkmen"),
        new("az", "Azərbaycanca", "Azerbaijani"),
        new("tt", "Татарча", "Tatar"),
        new("ka", "ქართული", "Georgian"),
        new("hy", "Հայերեն", "Armenian"),
        new("el", "Ελληνικά", "Greek"),
        new("bg", "Български", "Bulgarian"),
        new("sr", "Српски", "Serbian"),
        new("hr", "Hrvatski", "Croatian"),
        new("bs", "Bosanski", "Bosnian"),
        new("sl", "Slovenščina", "Slovenian"),
        new("mk", "Македонски", "Macedonian"),
        new("sq", "Shqip", "Albanian"),
        new("ro", "Română", "Romanian"),
        new("hu", "Magyar", "Hungarian"),
        new("cs", "Čeština", "Czech"),
        new("sk", "Slovenčina", "Slovak"),
        new("sv", "Svenska", "Swedish"),
        new("da", "Dansk", "Danish"),
        new("nb", "Norsk bokmål", "Norwegian"),
        new("fi", "Suomi", "Finnish"),
        new("is", "Íslenska", "Icelandic"),
        new("et", "Eesti", "Estonian"),
        new("lv", "Latviešu", "Latvian"),
        new("lt", "Lietuvių", "Lithuanian"),
        new("be", "Беларуская", "Belarusian"),
        new("ga", "Gaeilge", "Irish"),
        new("cy", "Cymraeg", "Welsh"),
        new("gd", "Gàidhlig", "Scottish Gaelic"),
        new("eu", "Euskara", "Basque"),
        new("ca", "Català", "Catalan"),
        new("gl", "Galego", "Galician"),
        new("mt", "Malti", "Maltese"),
        new("lb", "Lëtzebuergesch", "Luxembourgish"),
        new("fy", "Frysk", "Frisian"),
        new("af", "Afrikaans", "Afrikaans"),
        new("sw", "Kiswahili", "Swahili"),
        new("am", "አማርኛ", "Amharic"),
        new("ha", "Hausa", "Hausa"),
        new("yo", "Yorùbá", "Yoruba"),
        new("ig", "Igbo", "Igbo"),
        new("zu", "isiZulu", "Zulu"),
        new("xh", "isiXhosa", "Xhosa"),
        new("so", "Soomaali", "Somali"),
        new("rw", "Kinyarwanda", "Kinyarwanda"),
        new("mg", "Malagasy", "Malagasy"),
        new("ps", "پښتو", "Pashto", true),
        new("ku", "Kurdî", "Kurdish"),
        new("ckb", "کوردی", "Central Kurdish", true),
        new("sd", "سنڌي", "Sindhi", true),
        new("ug", "ئۇيغۇرچە", "Uyghur", true),
        new("tg", "Тоҷикӣ", "Tajik"),
        new("eo", "Esperanto", "Esperanto"),
        new("jv", "Basa Jawa", "Javanese"),
        new("su", "Basa Sunda", "Sundanese"),
        new("ceb", "Cebuano", "Cebuano"),
        new("mi", "Te Reo Māori", "Maori"),
    };
}

/// <summary>XAML: Text="{l:T 'Makrolarım|My macros'}"</summary>
[MarkupExtensionReturnType(typeof(string))]
public class T : MarkupExtension
{
    public T() { }
    public T(string value) { Value = value; }
    public string Value { get; set; } = "";
    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.Pick(Value);
}
