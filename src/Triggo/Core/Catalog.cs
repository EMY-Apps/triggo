using System;
using System.Collections.Generic;
using System.Linq;
using static Triggo.Core.Loc;

namespace Triggo.Core;

public enum Cat { Trigger, Condition, Action }

/// <summary>Alan türleri: arayüz bunlara göre uygun kontrolü çizer.</summary>
public enum FT { Text, Multi, Secret, Hotkey, Number, Choice, App, File, Point, Time, Days, Bool, Folder, Macro }

public record Opt(string Value, string Label);

public class Field
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public FT Type { get; init; }
    public string Default { get; init; } = "";
    public string? Hint { get; init; }
    public Opt[]? Options { get; init; }
    public bool Optional { get; init; }
    /// <summary>Kutunun altında gösterilen açıklama.</summary>
    public string? Note { get; init; }
    /// <summary>Ayrıntılı ayar: formda "Daha fazla seçenek" okunun altında durur.</summary>
    public bool Advanced { get; init; }
}

public class StepDef
{
    public string Kind { get; init; } = "";
    public Cat Cat { get; init; }
    public string Icon { get; init; } = "";
    public string Title { get; init; } = "";
    public string Desc { get; init; } = "";
    /// <summary>Seçicide başlık altında gruplamak için.</summary>
    public string Group { get; init; } = "";
    public Field[] Fields { get; init; } = Array.Empty<Field>();
    public Func<Step, string> Summary { get; init; } = _ => "";
    /// <summary>İleri seviye adım: seçicide grubun "daha fazla" okunun altında durur (aramada her zaman çıkar).</summary>
    public bool Advanced { get; init; }

    public Step NewStep()
    {
        var s = new Step { Kind = Kind };
        foreach (var f in Fields) if (f.Default != "") s.Args[f.Key] = f.Default;
        return s;
    }
}

/// <summary>
/// Tüm tetikleyici / koşul / eylem tanımları. Yeni bir eylem eklemek için:
/// 1) buraya bir StepDef ekleyin, 2) Engine.RunAction içine bir "case" yazın. Bu kadar.
/// </summary>
public static class Catalog
{
    public static readonly List<StepDef> All = Build();

    public static StepDef? Get(string kind) => All.FirstOrDefault(d => d.Kind == kind);
    public static IEnumerable<StepDef> Of(Cat c) => All.Where(d => d.Cat == c);

    public static string Summarize(Step s)
    {
        var d = Get(s.Kind);
        if (d == null) return s.Kind;
        try { return d.Summary(s); } catch { return d.Title; }
    }

    // --- Ortak seçenekler ---
    static Opt[] MouseButtons() => new[]
    {
        new Opt("middle", S("Orta tuş (tekerlek)", "Middle button (wheel)")),
        new Opt("x1", S("Yan tuş 1 (geri)", "Side button 1 (back)")),
        new Opt("x2", S("Yan tuş 2 (ileri)", "Side button 2 (forward)")),
    };

    static Opt[] Modifiers() => new[]
    {
        new Opt("none", S("Yok", "None")),
        new Opt("ctrl", "Ctrl"), new Opt("shift", "Shift"), new Opt("alt", "Alt"),
    };

    /// <summary>Her eylemin "Daha fazla seçenek" altındaki ortak ayarları (anahtarları "_" ile başlar, Engine.RunStep uygular).</summary>
    public static Field[] CommonFields(Cat cat) => cat != Cat.Action ? Array.Empty<Field>() : new[]
    {
        new Field { Key = "_delay", Label = S("Bu adımdan önce bekle (sn)", "Wait before this step (s)"), Type = FT.Number, Default = "0", Advanced = true },
        new Field { Key = "_err", Label = S("Bu adım hata verirse", "If this step fails"), Type = FT.Choice, Default = "stop", Advanced = true, Options = new[] {
            new Opt("stop", S("Makroyu durdur", "Stop the macro")), new Opt("continue", S("Atla ve devam et", "Skip it and continue")) } },
        new Field { Key = "_off", Label = S("Bu adımı geçici olarak atla", "Temporarily skip this step"), Type = FT.Bool, Default = "0", Advanced = true },
    };

    public static string OptLabel(Field f, string value) =>
        f.Options?.FirstOrDefault(o => o.Value == value)?.Label ?? value;

    static string OptOf(Step s, string kind, string key)
    {
        var f = Get(kind)?.Fields.FirstOrDefault(x => x.Key == key);
        return f == null ? s.Get(key) : OptLabel(f, s.Get(key, f.Default));
    }

    public static string DaysText(string days)
    {
        if (string.IsNullOrEmpty(days) || days == "1234567") return S("her gün", "every day");
        if (days == "12345") return S("hafta içi", "weekdays");
        if (days == "67") return S("hafta sonu", "weekends");
        var names = DayNames();
        return string.Join(", ", days.Where(char.IsDigit).Select(c => names[(c - '1') % 7]));
    }

    static string Q(string v) => $"“{v}”";
    static string Neg(Step s, string yes, string no) => s.Negate ? no : yes;
    static string App(Step s, string key = "app") => s.Get(key, S("(uygulama seçilmedi)", "(no app)"));

    // --- Seçicideki gruplar (sırası burada belirlenir) ---
    static string GInput => S("Klavye, fare ve ses", "Keyboard, mouse & voice");
    static string GApps => S("Uygulamalar ve pencereler", "Apps & windows");
    static string GTime => S("Zaman", "Time");
    static string GSystem => S("Sistem", "System");
    static string GOther => S("Diğer", "Other");
    static string GKeyboard => S("Klavye", "Keyboard");
    static string GMouse => S("Fare ve ekran", "Mouse & screen");
    static string GFlow => S("Akış", "Flow");
    static string GData => S("Dosya, pano ve komut", "Files, clipboard & commands");
    static string GMedia => S("Sistem ve medya", "System & media");
    static string GSettings => S("Windows ayarları", "Windows settings");

    static List<StepDef> Build()
    {
        var triggerOrder = new[] { GInput, GApps, GTime, GSystem, GSettings, GOther };
        var condOrder = new[] { GApps, GTime, GSettings, GSystem };
        var actionOrder = new[] { GKeyboard, GMouse, GApps, GFlow, GSettings, GData, GMedia };
        return Defs().Select((d, i) => (d, i))
            .OrderBy(x => (int)x.d.Cat)
            .ThenBy(x => Array.IndexOf(x.d.Cat switch { Cat.Action => actionOrder, Cat.Condition => condOrder, _ => triggerOrder }, x.d.Group) switch { < 0 => 99, var g => g })
            .ThenBy(x => x.i)
            .Select(x => x.d).ToList();
    }

    static string FolderName(string path)
    {
        var n = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
        return n.Length > 0 ? n : path;
    }

    static string MacroName(Step s, string key = "macro") =>
        Guid.TryParse(s.Get(key), out var id) && Store.Find(id) is { } m ? Q(m.Name) : S("(makro seçilmedi)", "(no macro)");

    static List<StepDef> Defs() => new()
    {
        // ================= TETİKLEYİCİLER =================
        new() { Kind = "hotkey", Group = GInput, Cat = Cat.Trigger, Icon = "",
            Title = S("Tuşlara basınca", "Keys pressed"),
            Desc = S("Ctrl + Alt + P, tek bir harf ya da A + E gibi aynı anda", "Ctrl + Alt + P, a single letter, or A + E together"),
            Fields = new[] {
                new Field { Key = "keys", Label = S("Tuş ya da tuşlar", "Key or keys"), Type = FT.Hotkey,
                    Hint = S("Kutuya tıkla, tuşlara aynı anda bas", "Click the box, press the keys together"),
                    Note = S("İstediğin kadar tuş olabilir: F9, Q, A + E, A + S + D, Ctrl + Shift + K… Tek harf ya da harf grubu seçersen "
                           + "o harfler makro açıkken (ve koşullar sağlanırken) yazı yazmaz; koşul ekleyerek sadece bir uygulamada çalıştırabilirsin.",
                             "Any number of keys: F9, Q, A + E, A + S + D, Ctrl + Shift + K… If you use plain letters they won't type "
                           + "while the macro is on (and its conditions hold); add a condition to limit it to one app.") },
                new Field { Key = "presses", Label = S("Kaç kez basılınca", "Fire after"), Type = FT.Choice, Default = "1", Advanced = true, Options = new[] {
                    new Opt("1", S("Bir kez basınca", "One press")), new Opt("2", S("İki kez art arda basınca", "Double press")),
                    new Opt("3", S("Üç kez art arda basınca", "Triple press")) },
                    Note = S("Art arda basışlar arasında en fazla yarım saniye olmalı.", "Presses must be within half a second of each other.") },
                new Field { Key = "pass", Label = S("Tuşlar normal işini de yapsın", "Keys keep their normal function too"), Type = FT.Bool, Default = "0", Advanced = true } },
            Summary = s => s.Get("keys", "—") + s.GetInt("presses", 1) switch { 2 => " ×2", 3 => " ×3", _ => "" } },

        new() { Kind = "textShortcut", Group = GInput, Cat = Cat.Trigger, Icon = "",
            Title = S("Bir kısaltma yazınca", "Abbreviation typed"),
            Desc = S("Örn. ;mail yazınca e-postanı yazsın", "e.g. type ;mail to insert your email"),
            Fields = new[] {
                new Field { Key = "text", Label = S("Kısaltma", "Abbreviation"), Type = FT.Text, Hint = ";mail" },
                new Field { Key = "erase", Label = S("Yazılan kısaltmayı sil", "Erase the typed abbreviation"), Type = FT.Bool, Default = "1", Advanced = true } },
            Summary = s => F("{0} yazınca", "{0} typed", Q(s.Get("text"))) },

        new() { Kind = "mouseButton", Group = GInput, Cat = Cat.Trigger, Icon = "",
            Title = S("Fare tuşuna basınca", "Mouse button pressed"),
            Desc = S("Orta tuş veya yan tuşlar", "Middle or side buttons"),
            Fields = new[] {
                new Field { Key = "button", Label = S("Tuş", "Button"), Type = FT.Choice, Default = "x1", Options = MouseButtons() },
                new Field { Key = "mod", Label = S("Birlikte basılı tuş", "Held modifier"), Type = FT.Choice, Default = "none", Options = Modifiers() } },
            Summary = s => (s.Get("mod", "none") == "none" ? "" : OptOf(s, "mouseButton", "mod") + " + ") + OptOf(s, "mouseButton", "button") },

        new() { Kind = "appStart", Group = GApps, Cat = Cat.Trigger, Icon = "",
            Title = S("Bir uygulama açılınca", "App opened"),
            Desc = S("Seçtiğin uygulama açılınca", "When the app you pick starts"),
            Fields = new[] { new Field { Key = "app", Label = S("Uygulama", "App"), Type = FT.App } },
            Summary = s => F("{0} açılınca", "{0} opened", App(s)) },

        new() { Kind = "appClose", Group = GApps, Cat = Cat.Trigger, Icon = "", Advanced = true,
            Title = S("Bir uygulama kapanınca", "App closed"),
            Desc = S("Örn. oyun kapanınca", "e.g. when a game exits"),
            Fields = new[] { new Field { Key = "app", Label = S("Uygulama", "App"), Type = FT.App } },
            Summary = s => F("{0} kapanınca", "{0} closed", App(s)) },

        new() { Kind = "windowFocus", Group = GApps, Cat = Cat.Trigger, Icon = "", Advanced = true,
            Title = S("Bir uygulamaya geçince", "Switched to an app"),
            Desc = S("Penceresi öne gelince", "When its window comes to front"),
            Fields = new[] { new Field { Key = "app", Label = S("Uygulama", "App"), Type = FT.App } },
            Summary = s => F("{0} öne gelince", "{0} focused", App(s)) },

        new() { Kind = "schedule", Group = GTime, Cat = Cat.Trigger, Icon = "",
            Title = S("Belirli bir saatte", "At a time"),
            Desc = S("Örn. her sabah 09:00'da", "e.g. every morning at 09:00"),
            Fields = new[] {
                new Field { Key = "time", Label = S("Saat", "Time"), Type = FT.Time, Default = "09:00" },
                new Field { Key = "days", Label = S("Günler", "Days"), Type = FT.Days, Default = "1234567" } },
            Summary = s => $"{DaysText(s.Get("days", "1234567"))} {s.Get("time", "09:00")}" },

        new() { Kind = "interval", Group = GTime, Cat = Cat.Trigger, Icon = "",
            Title = S("Belirli aralıklarla", "Every X minutes"),
            Desc = S("Örn. her 30 dakikada bir", "e.g. every 30 minutes"),
            Fields = new[] { new Field { Key = "minutes", Label = S("Kaç dakikada bir", "Every how many minutes"), Type = FT.Number, Default = "30" } },
            Summary = s => F("her {0} dakikada", "every {0} min", s.Get("minutes", "30")) },

        new() { Kind = "idle", Group = GTime, Cat = Cat.Trigger, Icon = "",
            Title = S("Bilgisayar boşta kalınca", "PC is idle"),
            Desc = S("Klavye ve fare kullanılmayınca", "No keyboard or mouse input"),
            Fields = new[] { new Field { Key = "minutes", Label = S("Kaç dakika boşta", "Idle minutes"), Type = FT.Number, Default = "10" } },
            Summary = s => F("{0} dk boşta kalınca", "idle for {0} min", s.Get("minutes", "10")) },

        new() { Kind = "startup", Group = GSystem, Cat = Cat.Trigger, Icon = "",
            Title = S("Bilgisayar açılınca", "On startup"),
            Desc = S("Triggo başlarken bir kez", "Once, when Triggo starts"),
            Summary = s => S("açılışta", "on startup") },

        new() { Kind = "clipboardChange", Group = GSystem, Cat = Cat.Trigger, Icon = "\uE77F",
            Title = S("Bir şey kopyalanınca", "Something copied"),
            Desc = S("Panoya yeni bir metin gelince", "When new text lands on the clipboard"),
            Fields = new[] { new Field { Key = "contains", Label = S("Sadece şunu içeriyorsa (opsiyonel)", "Only if it contains (optional)"), Type = FT.Text, Optional = true,
                Hint = S("Örn. https://", "e.g. https://") } },
            Summary = s => s.Get("contains") == "" ? S("kopyalanınca", "on copy") : F("{0} kopyalanınca", "{0} copied", Q(s.Get("contains"))) },

        new() { Kind = "usbDrive", Group = GSystem, Cat = Cat.Trigger, Icon = "\uE88E",
            Title = S("USB / disk takılınca", "USB / drive plugged"),
            Desc = S("Flaş bellek, harici disk, SD kart", "Flash drive, external disk, SD card"),
            Fields = new[] { new Field { Key = "event", Label = S("Ne zaman", "When"), Type = FT.Choice, Default = "in", Options = new[] {
                new Opt("in", S("Takılınca", "Plugged in")), new Opt("out", S("Çıkarılınca", "Removed")) },
                Note = S("Sonraki adımlarda {surucu} yazarsan sürücü harfiyle değişir (ör. E:\\).", "Use {drive} in later steps for the drive letter (e.g. E:\\).") } },
            Summary = s => F("USB {0}", "USB {0}", OptOf(s, "usbDrive", "event").ToLowerInvariant()) },

        new() { Kind = "fileChange", Group = GSystem, Cat = Cat.Trigger, Icon = "\uE8B7", Advanced = true,
            Title = S("Klasörde dosya değişince", "File changes in a folder"),
            Desc = S("Örn. İndirilenler'e dosya gelince", "e.g. a file lands in Downloads"),
            Fields = new[] {
                new Field { Key = "folder", Label = S("Klasör", "Folder"), Type = FT.Folder },
                new Field { Key = "event", Label = S("Ne olunca", "When"), Type = FT.Choice, Default = "created", Options = new[] {
                    new Opt("created", S("Yeni dosya gelince", "A file is added")), new Opt("changed", S("Dosya değişince", "A file changes")),
                    new Opt("deleted", S("Dosya silinince", "A file is deleted")), new Opt("any", S("Herhangi bir değişiklikte", "Any change")) } },
                new Field { Key = "filter", Label = S("Sadece bu dosyalar (opsiyonel)", "Only these files (optional)"), Type = FT.Text, Optional = true, Hint = "*.pdf", Advanced = true,
                    Note = S("Sonraki adımlarda {dosya} yazarsan dosyanın yolu yazılır.", "Use {file} in later steps for the file's path.") },
                new Field { Key = "sub", Label = S("Alt klasörleri de izle", "Include subfolders"), Type = FT.Bool, Default = "0", Advanced = true } },
            Summary = s => FolderName(s.Get("folder")) + " · " + OptOf(s, "fileChange", "event") },

        new() { Kind = "power", Group = GSystem, Cat = Cat.Trigger, Icon = "\uE83F",
            Title = S("Şarj durumu değişince", "Power changes"),
            Desc = S("Şarja takılınca, çıkarılınca, pil azalınca", "Plugged, unplugged, battery low"),
            Fields = new[] {
                new Field { Key = "event", Label = S("Ne zaman", "When"), Type = FT.Choice, Default = "unplug", Options = new[] {
                    new Opt("plug", S("Şarja takılınca", "Plugged in")), new Opt("unplug", S("Şarjdan çıkarılınca", "Unplugged")),
                    new Opt("low", S("Pil şu yüzdenin altına düşünce", "Battery drops below")) } },
                new Field { Key = "percent", Label = S("Yüzde (sadece pil azalınca)", "Percent (battery low only)"), Type = FT.Number, Default = "20" } },
            Summary = s => s.Get("event", "unplug") == "low" ? F("pil %{0} altında", "battery below {0}%", s.Get("percent", "20")) : OptOf(s, "power", "event") },

        new() { Kind = "lockScreen", Group = GSystem, Cat = Cat.Trigger, Icon = "\uE72E", Advanced = true,
            Title = S("Bilgisayar kilitlenince / açılınca", "PC locked / unlocked"),
            Desc = S("Win + L ya da oturum kilidi", "Win + L or session lock"),
            Fields = new[] { new Field { Key = "event", Label = S("Ne zaman", "When"), Type = FT.Choice, Default = "unlock", Options = new[] {
                new Opt("unlock", S("Kilit açılınca", "Unlocked")), new Opt("lock", S("Kilitlenince", "Locked")) } } },
            Summary = s => OptOf(s, "lockScreen", "event") },

        new() { Kind = "network", Group = GSystem, Cat = Cat.Trigger, Icon = "\uE701", Advanced = true,
            Title = S("İnternet bağlanınca / kesilince", "Network connected / lost"),
            Desc = S("Wi-Fi ya da kablo", "Wi-Fi or cable"),
            Fields = new[] { new Field { Key = "event", Label = S("Ne zaman", "When"), Type = FT.Choice, Default = "up", Options = new[] {
                new Opt("up", S("Bağlanınca", "Connected")), new Opt("down", S("Kesilince", "Disconnected")) } } },
            Summary = s => F("ağ {0}", "network {0}", OptOf(s, "network", "event").ToLowerInvariant()) },

        new() { Kind = "manual", Group = GOther, Cat = Cat.Trigger, Icon = "",
            Title = S("Sadece elle", "Manually"),
            Desc = S("Uygulamadan veya tepsi menüsünden çalıştır", "Run from the app or tray menu"),
            Summary = s => S("elle çalıştırınca", "run manually") },

        new() { Kind = "voice", Group = GInput, Cat = Cat.Trigger, Icon = "\uE720",
            Title = S("Sesli komut söyleyince", "Voice command"),
            Desc = S("Örn. “sesi kapat” deyince", "e.g. say “mute the sound”"),
            Fields = new[] {
                new Field { Key = "phrase", Label = S("Söylenecek söz", "Phrase to say"), Type = FT.Text, Hint = S("Örn. sesi kapat", "e.g. mute the sound"),
                    Note = S("Kısa ve net 2–4 kelime en iyisi. Birebir aynı söylemen gerekmez: “sesi kapat” yerine “sesi kapatır mısın” de çalışır. Sesli komutlar Ayarlar'dan açılınca çalışır; tamamen bu bilgisayarda, internetsiz tanınır.",
                             "Short and clear, 2–4 words works best. You don't have to say it word for word: “please mute the sound” also works. Works once voice commands are turned on in Settings; recognized fully on this PC, offline.") } },
            Summary = s => Q(s.Get("phrase")) },

        new() { Kind = "settingChanged", Group = GSettings, Cat = Cat.Trigger, Icon = "\uE713",
            Title = S("Bir ayar değişince", "A setting changes"),
            Desc = S("Wi-Fi, Bluetooth, ses, mikrofon, tema, internet", "Wi-Fi, Bluetooth, sound, mic, theme, internet"),
            Fields = new[] {
                new Field { Key = "what", Label = S("Hangi ayar", "Which setting"), Type = FT.Choice, Default = "wifi", Options = SettingOpts() },
                new Field { Key = "to", Label = S("Ne olunca", "When it turns"), Type = FT.Choice, Default = "off", Options = new[] {
                    new Opt("on", S("Açılınca", "On")), new Opt("off", S("Kapanınca", "Off")), new Opt("any", S("Her değişince", "Any change")) },
                    Note = S("Ses ve mikrofonda “açılınca” sessize alınınca demektir; temada koyu tema açılınca.",
                             "For sound and mic “on” means muted; for theme it means dark mode.") } },
            Summary = s => OptOf(s, "settingChanged", "what") + " · " + OptOf(s, "settingChanged", "to").ToLowerInvariant() },

        new() { Kind = "wifiJoin", Group = GSettings, Cat = Cat.Trigger, Icon = "\uE701", Advanced = true,
            Title = S("Bir Wi-Fi ağına bağlanınca", "Joined a Wi-Fi network"),
            Desc = S("Örn. ev ağına bağlanınca", "e.g. when you get home"),
            Fields = new[] {
                new Field { Key = "name", Label = S("Ağ adı (boş = herhangi biri)", "Network name (empty = any)"), Type = FT.Text, Optional = true, Hint = S("Örn. EvAgi", "e.g. HomeWiFi") },
                new Field { Key = "event", Label = S("Ne zaman", "When"), Type = FT.Choice, Default = "in", Options = new[] {
                    new Opt("in", S("Bağlanınca", "Connected")), new Opt("out", S("Ayrılınca", "Disconnected")) },
                    Note = S("Sonraki adımlarda {ag} yazarsan ağın adı yazılır.", "Use {network} in later steps for the network's name.") } },
            Summary = s => (s.Get("name") == "" ? "Wi-Fi" : Q(s.Get("name"))) + " · " + OptOf(s, "wifiJoin", "event").ToLowerInvariant() },

        new() { Kind = "shortcut", Group = GOther, Cat = Cat.Trigger, Icon = "\uE71B",
            Title = S("Kısayola tıklayınca", "Shortcut clicked"),
            Desc = S("Masaüstüne ya da Başlat menüsüne simge koyar", "Puts an icon on the desktop or Start menu"),
            Fields = new[] {
                new Field { Key = "place", Label = S("Simge nereye konsun", "Where to put the icon"), Type = FT.Choice, Default = "desktop", Options = new[] {
                    new Opt("desktop", S("Masaüstüne", "Desktop")), new Opt("start", S("Başlat menüsüne", "Start menu")),
                    new Opt("both", S("İkisine de", "Both")) },
                    Note = S("Makroyu kaydedince simge oluşur; makroyu silince kaldırılır. Simgeye çift tıklayınca makro çalışır.",
                             "The icon appears when you save and is removed when you delete the macro. Double-click it to run the macro.") } },
            Summary = s => OptOf(s, "shortcut", "place") },

        // ================= KOŞULLAR =================
        new() { Kind = "activeApp", Group = GApps, Cat = Cat.Condition, Icon = "",
            Title = S("Şu uygulama öndeyse", "App is in front"),
            Desc = S("Sadece seçtiğin uygulama öndeyken", "Only while the app you pick is in front"),
            Fields = new[] { new Field { Key = "app", Label = S("Uygulama", "App"), Type = FT.App } },
            Summary = s => Neg(s, F("{0} öndeyse", "{0} is in front", App(s)), F("{0} önde değilse", "{0} is not in front", App(s))) },

        new() { Kind = "windowTitle", Group = GApps, Cat = Cat.Condition, Advanced = true, Icon = "",
            Title = S("Pencere başlığı içeriyorsa", "Window title contains"),
            Desc = S("Pencere başlığında bir kelime geçiyorsa", "The window title contains a word"),
            Fields = new[] { new Field { Key = "text", Label = S("Başlıkta geçen yazı", "Text in title"), Type = FT.Text } },
            Summary = s => Neg(s, F("başlıkta {0} varsa", "title has {0}", Q(s.Get("text"))), F("başlıkta {0} yoksa", "title lacks {0}", Q(s.Get("text")))) },

        new() { Kind = "processRunning", Group = GApps, Cat = Cat.Condition, Advanced = true, Icon = "",
            Title = S("Bir uygulama çalışıyorsa", "App is running"),
            Desc = S("Arka planda bile olsa", "Even in background"),
            Fields = new[] { new Field { Key = "app", Label = S("Uygulama", "App"), Type = FT.App } },
            Summary = s => Neg(s, F("{0} çalışıyorsa", "{0} is running", App(s)), F("{0} çalışmıyorsa", "{0} is not running", App(s))) },

        new() { Kind = "timeBetween", Group = GTime, Cat = Cat.Condition, Icon = "",
            Title = S("Saat aralığındaysa", "Between times"),
            Desc = S("Örn. 09:00 – 18:00 arası", "e.g. 09:00 – 18:00"),
            Fields = new[] {
                new Field { Key = "from", Label = S("Başlangıç", "From"), Type = FT.Time, Default = "09:00" },
                new Field { Key = "to", Label = S("Bitiş", "To"), Type = FT.Time, Default = "18:00" } },
            Summary = s => Neg(s, "", S("değil: ", "not ")) + $"{s.Get("from", "09:00")} – {s.Get("to", "18:00")}" },

        new() { Kind = "weekdays", Group = GTime, Cat = Cat.Condition, Icon = "",
            Title = S("Belirli günlerdeyse", "On certain days"),
            Desc = S("Örn. sadece hafta içi", "e.g. weekdays only"),
            Fields = new[] { new Field { Key = "days", Label = S("Günler", "Days"), Type = FT.Days, Default = "12345" } },
            Summary = s => Neg(s, "", S("değil: ", "not ")) + DaysText(s.Get("days", "12345")) },

        new() { Kind = "clipboardHas", Group = GSystem, Cat = Cat.Condition, Advanced = true, Icon = "\uE77F",
            Title = S("Panoda şu yazı varsa", "Clipboard contains"),
            Desc = S("Kopyalanan metinde geçiyorsa", "If the copied text contains it"),
            Fields = new[] { new Field { Key = "text", Label = S("Aranan yazı", "Text"), Type = FT.Text } },
            Summary = s => Neg(s, F("panoda {0} varsa", "clipboard has {0}", Q(s.Get("text"))), F("panoda {0} yoksa", "clipboard lacks {0}", Q(s.Get("text")))) },

        new() { Kind = "fileExists", Group = GSystem, Cat = Cat.Condition, Advanced = true, Icon = "\uE8A5",
            Title = S("Dosya / klasör varsa", "File / folder exists"),
            Desc = S("Örn. bir USB takılıysa ya da dosya oluştuysa", "e.g. a drive is in or a file was created"),
            Fields = new[] { new Field { Key = "path", Label = S("Yol", "Path"), Type = FT.File, Hint = @"E:\yedek" } },
            Summary = s => Neg(s, F("{0} varsa", "{0} exists", System.IO.Path.GetFileName(s.Get("path"))),
                                  F("{0} yoksa", "{0} is missing", System.IO.Path.GetFileName(s.Get("path")))) },

        new() { Kind = "onPower", Group = GSystem, Cat = Cat.Condition, Icon = "\uE83F",
            Title = S("Şarja takılıysa", "Plugged in"),
            Desc = S("Tersine çevirirsen: pilden çalışıyorsa", "Invert it for: running on battery"),
            Summary = s => Neg(s, S("şarjdaysa", "plugged in"), S("pildeyse", "on battery")) },

        new() { Kind = "textVisible", Group = GApps, Cat = Cat.Condition, Advanced = true, Icon = "\uE890",
            Title = S("Ekranda bir yazı görünüyorsa", "Text is on screen"),
            Desc = S("Örn. “Bağlantı kesildi” yazıyorsa", "e.g. “Disconnected” is shown"),
            Fields = new[] {
                new Field { Key = "text", Label = S("Aranan yazı", "Text"), Type = FT.Text },
                new Field { Key = "app", Label = S("Hangi uygulamada (boş = öndeki)", "In which app (empty = front)"), Type = FT.App, Optional = true } },
            Summary = s => Neg(s, F("ekranda {0} varsa", "{0} on screen", Q(s.Get("text"))), F("ekranda {0} yoksa", "{0} not on screen", Q(s.Get("text")))) },

        new() { Kind = "settingIs", Group = GSettings, Cat = Cat.Condition, Icon = "\uE713",
            Title = S("Bir ayar açıksa", "A setting is on"),
            Desc = S("Örn. Wi-Fi açıksa, ses kapalıysa", "e.g. Wi-Fi is on, sound is muted"),
            Fields = new[] {
                new Field { Key = "what", Label = S("Hangi ayar", "Which setting"), Type = FT.Choice, Default = "wifi", Options = SettingOpts() },
                new Field { Key = "state", Label = S("Durumu", "State"), Type = FT.Choice, Default = "on", Options = new[] {
                    new Opt("on", S("Açık", "On")), new Opt("off", S("Kapalı", "Off")) },
                    Note = S("Ses ve mikrofonda “açık” sessizde demektir; temada koyu tema.", "For sound and mic “on” means muted; for theme it means dark mode.") } },
            Summary = s => Neg(s, "", S("değil: ", "not ")) + OptOf(s, "settingIs", "what") + " · " + OptOf(s, "settingIs", "state").ToLowerInvariant() },

        new() { Kind = "wifiIs", Group = GSettings, Cat = Cat.Condition, Icon = "\uE701", Advanced = true,
            Title = S("Şu Wi-Fi ağına bağlıysa", "Connected to a Wi-Fi network"),
            Desc = S("Örn. sadece evdeyken", "e.g. only at home"),
            Fields = new[] { new Field { Key = "name", Label = S("Ağ adı", "Network name"), Type = FT.Text, Hint = S("Örn. EvAgi", "e.g. HomeWiFi") } },
            Summary = s => Neg(s, F("{0} ağındaysa", "on {0}", Q(s.Get("name"))), F("{0} ağında değilse", "not on {0}", Q(s.Get("name")))) },

        new() { Kind = "levelIs", Group = GSettings, Cat = Cat.Condition, Icon = "\uE767", Advanced = true,
            Title = S("Ses / pil / parlaklık seviyesi", "Volume / battery / brightness level"),
            Desc = S("Örn. pil %30'un altındaysa", "e.g. battery below 30%"),
            Fields = new[] {
                new Field { Key = "what", Label = S("Ne", "What"), Type = FT.Choice, Default = "battery", Options = new[] {
                    new Opt("battery", S("Pil", "Battery")), new Opt("volume", S("Ses seviyesi", "Volume")), new Opt("brightness", S("Parlaklık", "Brightness")) } },
                new Field { Key = "cmp", Label = S("Karşılaştırma", "Comparison"), Type = FT.Choice, Default = "below", Options = new[] {
                    new Opt("below", S("Şunun altındaysa", "Below")), new Opt("above", S("Şunun üstündeyse", "Above")) } },
                new Field { Key = "percent", Label = S("Yüzde", "Percent"), Type = FT.Number, Default = "30" } },
            Summary = s => Neg(s, "", S("değil: ", "not ")) + OptOf(s, "levelIs", "what") + (s.Get("cmp", "below") == "above" ? " > " : " < ") + "%" + s.Get("percent", "30") },

        // ================= EYLEMLER =================
        new() { Kind = "typeText", Group = GKeyboard, Cat = Cat.Action, Icon = "",
            Title = S("Yazı yaz", "Type text"),
            Desc = S("İmlecin olduğu yere yazar", "Types where the cursor is"),
            Fields = new[] {
                new Field { Key = "text", Label = S("Yazılacak metin", "Text to type"), Type = FT.Multi,
                    Hint = S("Değişkenler: {tarih} {saat} {pano} {kullanici}", "Variables: {date} {time} {clipboard} {user}") },
                new Field { Key = "enter", Label = S("Sonra Enter'a bas", "Press Enter after"), Type = FT.Bool, Default = "0" },
                new Field { Key = "method", Label = S("Nasıl yazılsın", "How to type"), Type = FT.Choice, Default = "type", Advanced = true, Options = new[] {
                    new Opt("type", S("Tuş tuş yaz", "Key by key")), new Opt("paste", S("Yapıştır (uzun metin ve emoji için hızlı)", "Paste (fast, good for long text and emoji)")) } } },
            Summary = s => Q(Short(s.Get("text"))) + (s.GetBool("enter") ? " + Enter" : "") },

        new() { Kind = "typeSecret", Group = GKeyboard, Cat = Cat.Action, Icon = "",
            Title = S("Şifre yaz", "Type a password"),
            Desc = S("Şifre bu bilgisayarda şifrelenmiş saklanır", "Stored encrypted on this PC"),
            Fields = new[] {
                new Field { Key = "secret", Label = S("Şifre", "Password"), Type = FT.Secret },
                new Field { Key = "enter", Label = S("Sonra Enter'a bas", "Press Enter after"), Type = FT.Bool, Default = "1" } },
            Summary = s => "••••••••" + (s.GetBool("enter") ? " + Enter" : "") },

        new() { Kind = "pressKeys", Group = GKeyboard, Cat = Cat.Action, Icon = "",
            Title = S("Tuşa bas", "Press keys"),
            Desc = S("Örn. Ctrl + C, Alt + Tab, Enter", "e.g. Ctrl + C, Alt + Tab, Enter"),
            Fields = new[] {
                new Field { Key = "keys", Label = S("Tuşlar", "Keys"), Type = FT.Hotkey },
                new Field { Key = "times", Label = S("Kaç kez", "How many times"), Type = FT.Number, Default = "1", Advanced = true },
                new Field { Key = "gap", Label = S("Basışlar arası bekleme (milisaniye)", "Pause between presses (ms)"), Type = FT.Number, Default = "30", Advanced = true } },
            Summary = s => s.Get("keys", "—") + (s.GetInt("times", 1) > 1 ? $" ×{s.GetInt("times", 1)}" : "") },

        new() { Kind = "click", Group = GMouse, Cat = Cat.Action, Icon = "",
            Title = S("Ekranda bir yere tıkla", "Click on screen"),
            Desc = S("Seçtiğin noktaya fareyle tıklar", "Clicks a point you pick"),
            Fields = new[] {
                new Field { Key = "point", Label = S("Konum", "Position"), Type = FT.Point, Default = "500,500" },
                new Field { Key = "how", Label = S("Tıklama", "Click"), Type = FT.Choice, Default = "left", Options = new[] {
                    new Opt("left", S("Sol tık", "Left click")), new Opt("double", S("Çift tık", "Double click")),
                    new Opt("right", S("Sağ tık", "Right click")), new Opt("middle", S("Orta tık", "Middle click")) } },
                new Field { Key = "where", Label = S("Nereye", "Where"), Type = FT.Choice, Default = "point", Options = new[] {
                    new Opt("point", S("Yukarıdaki konuma", "At the position above")), new Opt("here", S("Farenin olduğu yere", "Wherever the mouse is")) } },
                new Field { Key = "back", Label = S("Fareyi eski yerine götür", "Move mouse back"), Type = FT.Bool, Default = "1", Advanced = true },
                new Field { Key = "times", Label = S("Kaç kez tıklasın", "How many clicks"), Type = FT.Number, Default = "1", Advanced = true },
                new Field { Key = "gap", Label = S("Tıklamalar arası bekleme (milisaniye)", "Pause between clicks (ms)"), Type = FT.Number, Default = "100", Advanced = true } },
            Summary = s => OptOf(s, "click", "how") + (s.Get("where", "point") == "here" ? S(" · farenin yerinde", " · at the mouse") : $" @ {s.Get("point", "500,500").Replace(",", ", ")}") },

        new() { Kind = "scroll", Group = GMouse, Cat = Cat.Action, Icon = "\uE8CB",
            Title = S("Kaydır", "Scroll"),
            Desc = S("Fare tekerleğini yukarı/aşağı çevirir", "Turns the mouse wheel up or down"),
            Fields = new[] {
                new Field { Key = "dir", Label = S("Yön", "Direction"), Type = FT.Choice, Default = "down", Options = new[] {
                    new Opt("down", S("Aşağı", "Down")), new Opt("up", S("Yukarı", "Up")) } },
                new Field { Key = "amount", Label = S("Kaç çentik", "How many notches"), Type = FT.Number, Default = "3" } },
            Summary = s => $"{OptOf(s, "scroll", "dir")} ×{s.GetInt("amount", 3)}" },

        new() { Kind = "clickText", Group = GMouse, Cat = Cat.Action, Icon = "",
            Title = S("Yazıya dokun", "Tap on a text"),
            Desc = S("Ekrandaki bir yazıyı bulup tıklar", "Finds a text on screen and clicks it"),
            Fields = new[] {
                new Field { Key = "text", Label = S("Aranacak yazı", "Text to find"), Type = FT.Text, Hint = S("Örn. Gönder", "e.g. Send") },
                new Field { Key = "app", Label = S("Hangi uygulamada (boş = öndeki)", "In which app (empty = front)"), Type = FT.App, Optional = true },
                new Field { Key = "wait", Label = S("Bulana kadar en fazla bekle (sn)", "Max wait until found (s)"), Type = FT.Number, Default = "10", Advanced = true },
                new Field { Key = "method", Label = S("Arama yöntemi", "Search method"), Type = FT.Choice, Default = "smart", Advanced = true, Options = new[] {
                    new Opt("smart", S("Akıllı (önerilen)", "Smart (recommended)")),
                    new Opt("uia", S("Uygulama öğeleri", "App elements")),
                    new Opt("ocr", S("Ekranı okuyarak (OCR)", "Read the screen (OCR)")) } } },
            Summary = s => Q(s.Get("text")) + (s.Get("app") != "" ? F(" · {0} içinde", " · in {0}", s.Get("app")) : "") },

        new() { Kind = "openApp", Group = GApps, Cat = Cat.Action, Icon = "",
            Title = S("Uygulama / dosya aç", "Open app / file"),
            Desc = S("Program, dosya veya klasör", "Program, file or folder"),
            Fields = new[] {
                new Field { Key = "path", Label = S("Uygulama veya dosya", "App or file"), Type = FT.File, Hint = S(@"Örn. C:\Programlar\uygulama.exe", @"e.g. C:\Programs\app.exe") },
                new Field { Key = "args", Label = S("Parametreler (opsiyonel)", "Arguments (optional)"), Type = FT.Text, Optional = true, Advanced = true },
                new Field { Key = "state", Label = S("Pencere nasıl açılsın", "Window state"), Type = FT.Choice, Default = "normal", Advanced = true, Options = new[] {
                    new Opt("normal", S("Normal", "Normal")), new Opt("max", S("Tam ekran (büyük)", "Maximized")), new Opt("min", S("Simge durumunda (küçük)", "Minimized")) } },
                new Field { Key = "admin", Label = S("Yönetici olarak çalıştır", "Run as administrator"), Type = FT.Bool, Default = "0", Advanced = true },
                new Field { Key = "wait", Label = S("Penceresi açılana kadar bekle", "Wait for its window"), Type = FT.Bool, Default = "1", Advanced = true } },
            Summary = s => System.IO.Path.GetFileName(s.Get("path", "—")) },

        new() { Kind = "openUrl", Group = GApps, Cat = Cat.Action, Icon = "",
            Title = S("Web sitesi aç", "Open a website"),
            Desc = S("Varsayılan tarayıcıda", "In the default browser"),
            Fields = new[] { new Field { Key = "url", Label = "URL", Type = FT.Text, Default = "https://" } },
            Summary = s => s.Get("url").Replace("https://", "").Replace("http://", "") },

        new() { Kind = "focusApp", Group = GApps, Cat = Cat.Action, Icon = "", Advanced = true,
            Title = S("Uygulamayı öne getir", "Bring app to front"),
            Desc = S("Penceresine geçer", "Switches to its window"),
            Fields = new[] {
                new Field { Key = "app", Label = S("Uygulama", "App"), Type = FT.App },
                new Field { Key = "wait", Label = S("Bulana kadar en fazla bekle (sn)", "Max wait (s)"), Type = FT.Number, Default = "5", Advanced = true } },
            Summary = s => App(s) },

        new() { Kind = "wait", Group = GFlow, Cat = Cat.Action, Icon = "",
            Title = S("Bekle", "Wait"),
            Desc = S("Sonraki adımdan önce", "Before the next step"),
            Fields = new[] { new Field { Key = "seconds", Label = S("Saniye", "Seconds"), Type = FT.Number, Default = "1" } },
            Summary = s => F("{0} sn", "{0} s", s.Get("seconds", "1")) },

        new() { Kind = "runCommand", Group = GData, Cat = Cat.Action, Icon = "", Advanced = true,
            Title = S("Komut çalıştır", "Run a command"),
            Desc = S("PowerShell komutu (ileri seviye)", "PowerShell command (advanced)"),
            Fields = new[] {
                new Field { Key = "cmd", Label = S("Komut", "Command"), Type = FT.Multi, Hint = "Get-Date | Set-Clipboard" },
                new Field { Key = "hidden", Label = S("Gizli çalıştır", "Run hidden"), Type = FT.Bool, Default = "1", Advanced = true },
                new Field { Key = "output", Label = S("Bitmesini bekle, çıktıyı sakla", "Wait for it and keep the output"), Type = FT.Bool, Default = "0", Advanced = true,
                    Note = S("Sonraki adımlarda {cikti} yazarsan komutun yazdığı metin gelir.", "Use {output} in later steps for what the command printed.") } },
            Summary = s => Short(s.Get("cmd")) },

        new() { Kind = "clipboard", Group = GData, Cat = Cat.Action, Icon = "",
            Title = S("Panoya kopyala", "Copy to clipboard"),
            Desc = S("Metni panoya koyar", "Puts text on the clipboard"),
            Fields = new[] { new Field { Key = "text", Label = S("Metin", "Text"), Type = FT.Multi } },
            Summary = s => Q(Short(s.Get("text"))) },

        new() { Kind = "notify", Group = GMedia, Cat = Cat.Action, Icon = "",
            Title = S("Bildirim göster", "Show notification"),
            Desc = S("Köşede küçük bir mesaj", "A small message in the corner"),
            Fields = new[] {
                new Field { Key = "text", Label = S("Mesaj", "Message"), Type = FT.Text },
                new Field { Key = "title", Label = S("Başlık (opsiyonel)", "Title (optional)"), Type = FT.Text, Optional = true, Advanced = true, Hint = "Triggo" } },
            Summary = s => Q(Short(s.Get("text"))) },

        new() { Kind = "media", Group = GMedia, Cat = Cat.Action, Icon = "",
            Title = S("Medya ve ses", "Media & volume"),
            Desc = S("Oynat, durdur, sesi aç/kıs", "Play, pause, volume"),
            Fields = new[] {
                new Field { Key = "cmd", Label = S("İşlem", "Action"), Type = FT.Choice, Default = "playpause", Options = new[] {
                    new Opt("playpause", S("Oynat / Duraklat", "Play / Pause")), new Opt("next", S("Sonraki parça", "Next track")),
                    new Opt("prev", S("Önceki parça", "Previous track")), new Opt("volup", S("Sesi aç", "Volume up")),
                    new Opt("voldown", S("Sesi kıs", "Volume down")), new Opt("mute", S("Sessiz", "Mute")) } },
                new Field { Key = "times", Label = S("Kaç kez", "How many times"), Type = FT.Number, Default = "1", Advanced = true } },
            Summary = s => OptOf(s, "media", "cmd") + (s.GetInt("times", 1) > 1 ? $" ×{s.GetInt("times", 1)}" : "") },

        new() { Kind = "system", Group = GMedia, Cat = Cat.Action, Icon = "",
            Title = S("Sistem", "System"),
            Desc = S("Kilitle, ekranı kapat, uyku, kapat", "Lock, screen off, sleep, shut down"),
            Fields = new[] {
                new Field { Key = "cmd", Label = S("İşlem", "Action"), Type = FT.Choice, Default = "lock", Options = new[] {
                    new Opt("lock", S("Bilgisayarı kilitle", "Lock PC")), new Opt("monitorOff", S("Ekranı kapat", "Turn screen off")),
                    new Opt("desktop", S("Masaüstünü göster", "Show desktop")), new Opt("sleep", S("Uyku modu", "Sleep")),
                    new Opt("restart", S("Yeniden başlat", "Restart")), new Opt("shutdown", S("Bilgisayarı kapat", "Shut down")) } } },
            Summary = s => OptOf(s, "system", "cmd") },

        new() { Kind = "holdKey", Group = GKeyboard, Cat = Cat.Action, Icon = "\uE765", Advanced = true,
            Title = S("Tuşu basılı tut", "Hold a key"),
            Desc = S("Bir süre basılı tut, ya da bas / bırak", "Hold for a while, or press / release"),
            Fields = new[] {
                new Field { Key = "keys", Label = S("Tuş ya da tuşlar", "Key or keys"), Type = FT.Hotkey },
                new Field { Key = "mode", Label = S("Nasıl", "How"), Type = FT.Choice, Default = "hold", Options = new[] {
                    new Opt("hold", S("Şu kadar saniye basılı tut", "Hold for some seconds")),
                    new Opt("down", S("Bas ve basılı bırak", "Press and keep down")), new Opt("up", S("Bırak", "Release")) } },
                new Field { Key = "seconds", Label = S("Saniye (basılı tutarken)", "Seconds (when holding)"), Type = FT.Number, Default = "2" } },
            Summary = s => s.Get("keys", "—") + " · " + (s.Get("mode", "hold") == "hold" ? F("{0} sn", "{0} s", s.Get("seconds", "2")) : OptOf(s, "holdKey", "mode")) },

        new() { Kind = "transformText", Group = GKeyboard, Cat = Cat.Action, Icon = "\uE8D2", Advanced = true,
            Title = S("Seçili metni dönüştür", "Transform selected text"),
            Desc = S("BÜYÜK harf, küçük harf, boşlukları temizle…", "UPPERCASE, lowercase, trim spaces…"),
            Fields = new[] { new Field { Key = "cmd", Label = S("Dönüşüm", "Transform"), Type = FT.Choice, Default = "upper", Options = new[] {
                new Opt("upper", S("BÜYÜK HARF", "UPPERCASE")), new Opt("lower", S("küçük harf", "lowercase")),
                new Opt("title", S("Baş Harfler Büyük", "Title Case")), new Opt("sentence", S("Cümle düzeni", "Sentence case")),
                new Opt("trim", S("Fazla boşlukları temizle", "Clean up spaces")), new Opt("sort", S("Satırları sırala", "Sort lines")) } } },
            Summary = s => OptOf(s, "transformText", "cmd") },

        new() { Kind = "translate", Group = GKeyboard, Cat = Cat.Action, Icon = "\uF2B7",
            Title = S("Çevir", "Translate"),
            Desc = S("Seçili metni ya da yazdığın metni başka bir dile çevirir (internet gerekir)", "Translates the selected text, or text you write, into another language (needs internet)"),
            Fields = new[] {
                new Field { Key = "to", Label = S("Hangi dile", "Into"), Type = FT.Choice, Default = Loc.Lang == "en" ? "es" : "en", Options = Translator.TargetOptions() },
                new Field { Key = "text", Label = S("Çevrilecek metin", "Text to translate"), Type = FT.Multi, Optional = true,
                    Note = S("Boş bırakırsan seçili metin çevrilir. {pano} panodaki metni koyar.", "Leave empty to translate the selected text. {clipboard} inserts the clipboard.") },
                new Field { Key = "output", Label = S("Çeviriyi", "Put the translation"), Type = FT.Choice, Default = "replace", Options = new[] {
                    new Opt("replace", S("Seçili metnin yerine yaz", "In place of the selected text")),
                    new Opt("clipboard", S("Panoya kopyala", "On the clipboard")),
                    new Opt("notify", S("Bildirim olarak göster", "In a notification")) },
                    Note = S("Sonraki adımlarda {ceviri} yazarak da kullanabilirsin.", "Later steps can use it as {translation}.") },
                new Field { Key = "from", Label = S("Metnin dili", "From"), Type = FT.Choice, Default = "auto", Options = Translator.SourceOptions(), Advanced = true },
            },
            Summary = s => "→ " + OptOf(s, "translate", "to") + (s.Get("text").Trim().Length > 0 ? " · " + Q(Short(s.Get("text"))) : "") },

        new() { Kind = "moveMouse", Group = GMouse, Cat = Cat.Action, Icon = "\uE962", Advanced = true,
            Title = S("Fareyi taşı", "Move the mouse"),
            Desc = S("Bir noktaya ya da şu kadar kaydır", "To a point, or by an offset"),
            Fields = new[] {
                new Field { Key = "point", Label = S("Konum", "Position"), Type = FT.Point, Default = "500,500" },
                new Field { Key = "mode", Label = S("Nasıl", "How"), Type = FT.Choice, Default = "abs", Options = new[] {
                    new Opt("abs", S("Bu noktaya götür", "Go to this point")), new Opt("rel", S("Bu kadar kaydır (X, Y)", "Shift by (X, Y)")) } } },
            Summary = s => (s.Get("mode", "abs") == "rel" ? "± " : "@ ") + s.Get("point", "500,500").Replace(",", ", ") },

        new() { Kind = "drag", Group = GMouse, Cat = Cat.Action, Icon = "\uE7C2", Advanced = true,
            Title = S("Sürükle bırak", "Drag and drop"),
            Desc = S("Bir noktadan diğerine basılı sürükler", "Drags from one point to another"),
            Fields = new[] {
                new Field { Key = "from", Label = S("Nereden", "From"), Type = FT.Point, Default = "400,400" },
                new Field { Key = "to", Label = S("Nereye", "To"), Type = FT.Point, Default = "800,400" },
                new Field { Key = "ms", Label = S("Süre (milisaniye)", "Duration (ms)"), Type = FT.Number, Default = "400", Advanced = true } },
            Summary = s => $"{s.Get("from", "400,400").Replace(",", ", ")} → {s.Get("to", "800,400").Replace(",", ", ")}" },

        new() { Kind = "screenshot", Group = GMouse, Cat = Cat.Action, Icon = "\uE722",
            Title = S("Ekran görüntüsü al", "Take a screenshot"),
            Desc = S("Tüm ekran ya da öndeki pencere", "Whole screen or the front window"),
            Fields = new[] {
                new Field { Key = "area", Label = S("Ne", "What"), Type = FT.Choice, Default = "screen", Options = new[] {
                    new Opt("screen", S("Tüm ekran", "Whole screen")), new Opt("window", S("Öndeki pencere", "Front window")) } },
                new Field { Key = "to", Label = S("Nereye", "Where to"), Type = FT.Choice, Default = "both", Options = new[] {
                    new Opt("both", S("Dosyaya ve panoya", "File and clipboard")), new Opt("file", S("Sadece dosyaya", "File only")),
                    new Opt("clip", S("Sadece panoya", "Clipboard only")) } },
                new Field { Key = "folder", Label = S("Klasör (boş = Resimler\\Triggo)", "Folder (empty = Pictures\\Triggo)"), Type = FT.Folder, Optional = true, Advanced = true } },
            Summary = s => OptOf(s, "screenshot", "area") + " → " + OptOf(s, "screenshot", "to").ToLowerInvariant() },

        new() { Kind = "window", Group = GApps, Cat = Cat.Action, Icon = "\uE922", Advanced = true,
            Title = S("Pencereyi düzenle", "Arrange a window"),
            Desc = S("Büyüt, küçült, ortala, hep üstte tut", "Maximize, minimize, center, keep on top"),
            Fields = new[] {
                new Field { Key = "cmd", Label = S("İşlem", "Action"), Type = FT.Choice, Default = "maximize", Options = new[] {
                    new Opt("maximize", S("Tam ekran yap (büyüt)", "Maximize")), new Opt("minimize", S("Simge durumuna küçült", "Minimize")),
                    new Opt("restore", S("Eski boyutuna getir", "Restore")), new Opt("center", S("Ekranın ortasına al", "Center on screen")),
                    new Opt("topmost", S("Hep üstte tut (aç / kapat)", "Always on top (toggle)")), new Opt("close", S("Pencereyi kapat", "Close window")) } },
                new Field { Key = "app", Label = S("Hangi uygulamanın (boş = öndeki)", "Which app (empty = front)"), Type = FT.App, Optional = true } },
            Summary = s => OptOf(s, "window", "cmd") + (s.Get("app") != "" ? " · " + s.Get("app") : "") },

        new() { Kind = "closeApp", Group = GApps, Cat = Cat.Action, Icon = "\uE8BB",
            Title = S("Uygulamayı kapat", "Close an app"),
            Desc = S("Tüm pencereleriyle", "With all its windows"),
            Fields = new[] {
                new Field { Key = "app", Label = S("Uygulama", "App"), Type = FT.App },
                new Field { Key = "force", Label = S("Zorla kapat (kaydedilmemiş işler kaybolur)", "Force close (unsaved work is lost)"), Type = FT.Bool, Default = "0", Advanced = true } },
            Summary = s => App(s) + (s.GetBool("force") ? S(" · zorla", " · force") : "") },

        new() { Kind = "waitText", Group = GFlow, Cat = Cat.Action, Icon = "\uE721", Advanced = true,
            Title = S("Yazı görünene kadar bekle", "Wait for a text"),
            Desc = S("Ekranda bir yazı belirince (ya da kaybolunca) devam eder", "Continues when a text appears (or disappears)"),
            Fields = new[] {
                new Field { Key = "text", Label = S("Yazı", "Text"), Type = FT.Text, Hint = S("Örn. Yükleme tamamlandı", "e.g. Upload complete") },
                new Field { Key = "mode", Label = S("Ne zaman devam etsin", "Continue when"), Type = FT.Choice, Default = "appear", Options = new[] {
                    new Opt("appear", S("Yazı görününce", "It appears")), new Opt("disappear", S("Yazı kaybolunca", "It disappears")) } },
                new Field { Key = "app", Label = S("Hangi uygulamada (boş = öndeki)", "In which app (empty = front)"), Type = FT.App, Optional = true, Advanced = true },
                new Field { Key = "wait", Label = S("En fazla kaç saniye beklesin", "Max seconds to wait"), Type = FT.Number, Default = "60", Advanced = true },
                new Field { Key = "go", Label = S("Süre dolarsa yine de devam et", "Continue anyway on timeout"), Type = FT.Bool, Default = "0", Advanced = true } },
            Summary = s => Q(s.Get("text")) + " · " + OptOf(s, "waitText", "mode").ToLowerInvariant() },

        new() { Kind = "repeat", Group = GFlow, Cat = Cat.Action, Icon = "\uE8EE",
            Title = S("Tekrarla", "Repeat"),
            Desc = S("Üstteki adımları tekrar tekrar yap", "Run the steps above again and again"),
            Fields = new[] { new Field { Key = "times", Label = S("Kaç kez daha (0 = durdurana kadar)", "How many more times (0 = until stopped)"), Type = FT.Number, Default = "0",
                Note = S("Sonsuz tekrarı durdurmak için makroyu başlatan tuşa (ya da tetikleyiciye) tekrar bas, veya tepsi menüsünden “Çalışanları durdur”.",
                         "To stop an endless repeat press the macro's trigger again, or use “Stop running” in the tray menu.") } },
            Summary = s => s.GetInt("times", 0) <= 0 ? S("durdurana kadar ∞", "until stopped ∞") : F("×{0} daha", "×{0} more", s.GetInt("times", 0)) },

        new() { Kind = "confirm", Group = GFlow, Cat = Cat.Action, Icon = "\uE897", Advanced = true,
            Title = S("Onay iste", "Ask to continue"),
            Desc = S("“Evet” denirse devam eder, yoksa durur", "Continues on “Yes”, stops otherwise"),
            Fields = new[] { new Field { Key = "text", Label = S("Soru", "Question"), Type = FT.Text, Hint = S("Devam edilsin mi?", "Continue?") } },
            Summary = s => Q(Short(s.Get("text"))) },

        new() { Kind = "runMacro", Group = GFlow, Cat = Cat.Action, Icon = "\uE768", Advanced = true,
            Title = S("Başka bir makroyu çalıştır", "Run another macro"),
            Desc = S("Onun adımlarını burada yapar", "Runs its steps right here"),
            Fields = new[] { new Field { Key = "macro", Label = S("Makro", "Macro"), Type = FT.Macro } },
            Summary = s => MacroName(s) },

        new() { Kind = "toggleMacro", Group = GFlow, Cat = Cat.Action, Icon = "\uE8AB", Advanced = true,
            Title = S("Bir makroyu aç / kapat", "Turn a macro on / off"),
            Desc = S("Örn. oyun açılınca kısayolları devreye al", "e.g. enable shortcuts when a game starts"),
            Fields = new[] {
                new Field { Key = "macro", Label = S("Makro", "Macro"), Type = FT.Macro },
                new Field { Key = "mode", Label = S("İşlem", "Action"), Type = FT.Choice, Default = "toggle", Options = new[] {
                    new Opt("toggle", S("Aç / kapat (tersine çevir)", "Toggle")), new Opt("on", S("Aç", "Turn on")), new Opt("off", S("Kapat", "Turn off")) } } },
            Summary = s => MacroName(s) + " · " + OptOf(s, "toggleMacro", "mode").ToLowerInvariant() },

        new() { Kind = "writeFile", Group = GData, Cat = Cat.Action, Icon = "\uE70F", Advanced = true,
            Title = S("Dosyaya yaz", "Write to a file"),
            Desc = S("Bir metin dosyasına satır ekle ya da üzerine yaz", "Append a line or overwrite a text file"),
            Fields = new[] {
                new Field { Key = "path", Label = S("Dosya", "File"), Type = FT.File, Hint = @"C:\notlar\gunluk.txt" },
                new Field { Key = "text", Label = S("Metin", "Text"), Type = FT.Multi, Hint = S("Değişkenler: {tarih} {saat} {pano} {dosya}", "Variables: {date} {time} {clipboard} {file}") },
                new Field { Key = "mode", Label = S("Nasıl", "How"), Type = FT.Choice, Default = "append", Options = new[] {
                    new Opt("append", S("Sonuna yeni satır olarak ekle", "Append as a new line")), new Opt("overwrite", S("Üzerine yaz", "Overwrite")) } } },
            Summary = s => System.IO.Path.GetFileName(s.Get("path", "—")) + " · " + Q(Short(s.Get("text"), 24)) },

        new() { Kind = "playSound", Group = GMedia, Cat = Cat.Action, Icon = "\uE8D6",
            Title = S("Ses çal", "Play a sound"),
            Desc = S("Bir ses dosyası ya da Windows sesi", "A sound file or a Windows sound"),
            Fields = new[] {
                new Field { Key = "sound", Label = S("Ses", "Sound"), Type = FT.Choice, Default = "ding", Options = new[] {
                    new Opt("ding", S("Bilgi sesi", "Info chime")), new Opt("alert", S("Uyarı sesi", "Warning")),
                    new Opt("error", S("Hata sesi", "Error")), new Opt("file", S("Bir dosya (mp3, wav)", "A file (mp3, wav)")) } },
                new Field { Key = "file", Label = S("Dosya (sadece “Bir dosya” seçiliyse)", "File (only for “A file”)"), Type = FT.File, Optional = true },
                new Field { Key = "wait", Label = S("Bitene kadar bekle", "Wait until it ends"), Type = FT.Bool, Default = "0", Advanced = true } },
            Summary = s => s.Get("sound", "ding") == "file" ? System.IO.Path.GetFileName(s.Get("file", "—")) : OptOf(s, "playSound", "sound") },

        // --- Windows ayarları ---
        new() { Kind = "setWifi", Group = GSettings, Cat = Cat.Action, Icon = "\uE701",
            Title = S("Wi-Fi aç / kapat", "Wi-Fi on / off"),
            Desc = S("Kablosuz ağı açar ya da kapatır", "Turns wireless on or off"),
            Fields = new[] { new Field { Key = "mode", Label = S("İşlem", "Action"), Type = FT.Choice, Default = "off", Options = OnOffToggle() } },
            Summary = s => "Wi-Fi · " + OptOf(s, "setWifi", "mode").ToLowerInvariant() },

        new() { Kind = "setBluetooth", Group = GSettings, Cat = Cat.Action, Icon = "\uE702",
            Title = S("Bluetooth aç / kapat", "Bluetooth on / off"),
            Desc = S("Kulaklık, fare, telefon bağlantısı", "Headphones, mouse, phone"),
            Fields = new[] { new Field { Key = "mode", Label = S("İşlem", "Action"), Type = FT.Choice, Default = "on", Options = OnOffToggle() } },
            Summary = s => "Bluetooth · " + OptOf(s, "setBluetooth", "mode").ToLowerInvariant() },

        new() { Kind = "setVolume", Group = GSettings, Cat = Cat.Action, Icon = "\uE767",
            Title = S("Ses seviyesini ayarla", "Set the volume"),
            Desc = S("Belirli bir yüzdeye getir ya da sessize al", "Set a percentage or mute"),
            Fields = new[] {
                new Field { Key = "mode", Label = S("İşlem", "Action"), Type = FT.Choice, Default = "set", Options = new[] {
                    new Opt("set", S("Şu yüzdeye ayarla", "Set to a percentage")), new Opt("mute", S("Sessize al", "Mute")),
                    new Opt("unmute", S("Sesi geri aç", "Unmute")), new Opt("toggle", S("Sessiz aç / kapat", "Toggle mute")) } },
                new Field { Key = "percent", Label = S("Yüzde (sadece ayarlarken)", "Percent (when setting)"), Type = FT.Number, Default = "50" } },
            Summary = s => s.Get("mode", "set") == "set" ? "%" + s.Get("percent", "50") : OptOf(s, "setVolume", "mode") },

        new() { Kind = "setMic", Group = GSettings, Cat = Cat.Action, Icon = "\uE720", Advanced = true,
            Title = S("Mikrofonu sessize al", "Mute the microphone"),
            Desc = S("Toplantıda tek tuşla sustur", "One-key mute for meetings"),
            Fields = new[] { new Field { Key = "mode", Label = S("İşlem", "Action"), Type = FT.Choice, Default = "toggle", Options = new[] {
                new Opt("toggle", S("Aç / kapat (tersine çevir)", "Toggle")), new Opt("on", S("Sessize al", "Mute")), new Opt("off", S("Sesi aç", "Unmute")) } } },
            Summary = s => OptOf(s, "setMic", "mode") },

        new() { Kind = "setBrightness", Group = GSettings, Cat = Cat.Action, Icon = "\uE706",
            Title = S("Ekran parlaklığı", "Screen brightness"),
            Desc = S("Dizüstü ekranlarda parlaklığı ayarlar", "Sets brightness on laptop screens"),
            Fields = new[] {
                new Field { Key = "percent", Label = S("Yüzde", "Percent"), Type = FT.Number, Default = "70",
                    Note = S("Masaüstü monitörlerin çoğu bilgisayardan parlaklık ayarına izin vermez.", "Most desktop monitors don't allow brightness control from the PC.") } },
            Summary = s => "%" + s.Get("percent", "70") },

        new() { Kind = "setTheme", Group = GSettings, Cat = Cat.Action, Icon = "\uE793",
            Title = S("Koyu / açık tema", "Dark / light theme"),
            Desc = S("Windows ve uygulamaların renk modu", "Color mode of Windows and apps"),
            Fields = new[] { new Field { Key = "mode", Label = S("Tema", "Theme"), Type = FT.Choice, Default = "toggle", Options = new[] {
                new Opt("toggle", S("Değiştir (tersine çevir)", "Toggle")), new Opt("dark", S("Koyu", "Dark")), new Opt("light", S("Açık", "Light")) } } },
            Summary = s => OptOf(s, "setTheme", "mode") },

        new() { Kind = "setPowerMode", Group = GSettings, Cat = Cat.Action, Icon = "\uE945", Advanced = true,
            Title = S("Güç modu", "Power mode"),
            Desc = S("Pil tasarrufu, dengeli ya da en yüksek performans", "Battery saver, balanced or best performance"),
            Fields = new[] { new Field { Key = "mode", Label = S("Mod", "Mode"), Type = FT.Choice, Default = "balanced", Options = new[] {
                new Opt("saver", S("En iyi pil ömrü", "Best battery life")), new Opt("balanced", S("Dengeli", "Balanced")),
                new Opt("performance", S("En iyi performans", "Best performance")) } } },
            Summary = s => OptOf(s, "setPowerMode", "mode") },

        new() { Kind = "setWallpaper", Group = GSettings, Cat = Cat.Action, Icon = "\uE91B", Advanced = true,
            Title = S("Duvar kağıdını değiştir", "Change the wallpaper"),
            Desc = S("Masaüstü arka planı", "Desktop background"),
            Fields = new[] { new Field { Key = "file", Label = S("Resim", "Picture"), Type = FT.File, Hint = @"C:\Resimler\arka.jpg" } },
            Summary = s => System.IO.Path.GetFileName(s.Get("file", "—")) },

        new() { Kind = "wifiConnect", Group = GSettings, Cat = Cat.Action, Icon = "\uE701", Advanced = true,
            Title = S("Wi-Fi ağına bağlan", "Connect to Wi-Fi"),
            Desc = S("Daha önce bağlandığın bir ağa geç", "Switch to a network you've used before"),
            Fields = new[] { new Field { Key = "name", Label = S("Ağ adı (boş = bağlantıyı kes)", "Network name (empty = disconnect)"), Type = FT.Text, Optional = true, Hint = S("Örn. EvAgi", "e.g. HomeWiFi") } },
            Summary = s => s.Get("name") == "" ? S("bağlantıyı kes", "disconnect") : Q(s.Get("name")) },
    };

    static Opt[] OnOffToggle() => new[]
    {
        new Opt("on", S("Aç", "Turn on")), new Opt("off", S("Kapat", "Turn off")), new Opt("toggle", S("Aç / kapat (tersine çevir)", "Toggle")),
    };

    /// <summary>"Bir ayar değişince" ve "Bir ayar açıksa" için izlenebilen ayarlar (SystemCtl.Snapshot anahtarları).</summary>
    static Opt[] SettingOpts() => new[]
    {
        new Opt("wifi", "Wi-Fi"), new Opt("bluetooth", "Bluetooth"), new Opt("internet", S("İnternet bağlantısı", "Internet connection")),
        new Opt("mute", S("Ses (sessiz)", "Sound (muted)")), new Opt("mic", S("Mikrofon (sessiz)", "Microphone (muted)")),
        new Opt("dark", S("Koyu tema", "Dark theme")),
    };

    public static string Short(string s, int max = 38)
    {
        s = s.Replace("\r", "").Replace('\n', ' ');
        return s.Length <= max ? s : s[..max] + "…";
    }
}
