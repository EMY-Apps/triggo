using System;
using System.Collections.Generic;
using System.Linq;

namespace Triggo.Core;

/// <summary>Tetikleyici, koşul ya da eylem: tür + serbest parametreler.</summary>
public class Step
{
    public string Kind { get; set; } = "";
    public Dictionary<string, string> Args { get; set; } = new();
    /// <summary>Sadece koşullar için: "…değilse".</summary>
    public bool Negate { get; set; }

    public string Get(string key, string def = "") =>
        Args.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v) ? v : def;

    public int GetInt(string key, int def) => int.TryParse(Get(key), out var v) ? v : def;

    public bool GetBool(string key, bool def = false) =>
        Args.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v) ? v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) : def;

    public Step Clone() => new() { Kind = Kind, Args = new Dictionary<string, string>(Args), Negate = Negate };
}

public class Macro
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public Step? Trigger { get; set; }
    public List<Step> Conditions { get; set; } = new();
    public List<Step> Actions { get; set; } = new();
    public DateTime Created { get; set; } = DateTime.Now;

    // --- Ayrıntılı ayarlar (düzenleyicide "Daha fazla" okuyla açılır) ---
    /// <summary>Makro zaten çalışırken tetiklenirse: "auto" (tekrarlayan durur, diğeri yok sayılır), "ignore", "stop", "restart".</summary>
    public string WhenRunning { get; set; } = "auto";
    /// <summary>İki çalışma arasında en az bu kadar saniye geçsin (0 = sınır yok).</summary>
    public int CooldownSec { get; set; }
    /// <summary>Her çalıştığında köşede kısa bir bildirim göster.</summary>
    public bool NotifyOnRun { get; set; }

    public Macro Clone() => new()
    {
        Id = Id, Name = Name, Enabled = Enabled, Created = Created,
        WhenRunning = WhenRunning, CooldownSec = CooldownSec, NotifyOnRun = NotifyOnRun,
        Trigger = Trigger?.Clone(),
        Conditions = Conditions.Select(c => c.Clone()).ToList(),
        Actions = Actions.Select(a => a.Clone()).ToList(),
    };

    public bool IsComplete => Trigger != null && Actions.Count > 0;
}

public class AppSettings
{
    public string Language { get; set; } = "tr";
    /// <summary>"system" (Windows'u takip et), "light" ya da "dark".</summary>
    public string Theme { get; set; } = "system";
    /// <summary>Varsayılan kapalı: kullanıcı açmadıkça kayıt defterine dokunulmaz.</summary>
    public bool StartWithWindows { get; set; }
    public bool PauseAll { get; set; }
    public bool ShowNotifications { get; set; } = true;
    public bool Welcomed { get; set; }
    public int TypingDelayMs { get; set; } = 4;

    // --- Sesli komutlar (varsayılan kapalı: açılmadıkça mikrofona hiç dokunulmaz) ---
    public bool VoiceEnabled { get; set; }
    /// <summary>Ses modeli dili (boş = uygulama dili).</summary>
    public string VoiceLanguage { get; set; } = "";
    /// <summary>Ses tanıtıldıysa sadece o kişinin sesiyle çalışsın.</summary>
    public bool VoiceOnlyMe { get; set; } = true;
    /// <summary>Komut duyulunca köşede ne duyulduğunu göster.</summary>
    public bool VoiceShowHeard { get; set; } = true;
    /// <summary>Ses eşleşmesi: "loose", "normal", "strict".</summary>
    public string VoiceStrictness { get; set; } = "normal";
    /// <summary>Dinlenecek mikrofonun adı; boş = Windows'un varsayılanı.</summary>
    public string VoiceMic { get; set; } = "";
    /// <summary>Komutu birebir aynı söylemek gerekmesin: "siteye gir" yerine "siteyi aç" da çalışsın.</summary>
    public bool VoiceFlexible { get; set; } = true;
}

/// <summary>Bir tetikleyicinin ateşlendiği andaki bilgiler.</summary>
public class FireContext
{
    public int EraseChars { get; set; }
    /// <summary>Kullanıcı uygulamadan / tepsiden başlattı.</summary>
    public bool Manual { get; set; }
    /// <summary>"Dene" düğmesi: koşulları atla.</summary>
    public bool Test { get; set; }
    /// <summary>Tetikleyicinin verdiği değişkenler: {surucu}, {dosya}…</summary>
    public System.Collections.Generic.Dictionary<string, string> Vars { get; set; } = new();
}
