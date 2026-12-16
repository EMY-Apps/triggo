using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Triggo.Core;
using static Triggo.Core.Loc;

namespace Triggo.UI;

/// <summary>Listede bir makro kartının gösterdiği bilgiler.</summary>
public sealed class MacroVM : INotifyPropertyChanged
{
    public MacroVM(Macro m, int index) { M = m; Index = index; }

    public Macro M { get; }
    public int Index { get; }

    public string Name => string.IsNullOrWhiteSpace(M.Name) ? S("Adsız makro", "Untitled macro") : M.Name;
    public bool Enabled => M.Enabled;
    public string Icon => Catalog.Get(M.Trigger?.Kind ?? "")?.Icon ?? "";

    static readonly (string bg, string fg)[] Palette =
    {
        ("#2A7C5CFF", "#A38BFF"), ("#22FFB547", "#FFB547"), ("#224FB0FF", "#6FC0FF"),
        ("#222EE6A6", "#2EE6A6"), ("#22FF6FB5", "#FF7FBF"), ("#2238D9E0", "#4EE3EA"),
    };

    static readonly (string bg, string fg)[] LightPalette =
    {
        ("#1F6A48F0", "#5B3BE0"), ("#26FFA31A", "#A85F00"), ("#1F1B8FF0", "#1868B8"),
        ("#1F0CB37C", "#077A55"), ("#1FE0457F", "#B8295F"), ("#1F0E9AA3", "#0A7A82"),
    };

    (string bg, string fg) Colors
    {
        get
        {
            var p = Theme.IsLight ? LightPalette : Palette;
            return p[StableHash(M.Trigger?.Kind ?? "") % p.Length];
        }
    }

    /// <summary>string.GetHashCode her açılışta değişir; renk sabit kalsın diye basit sabit özet.</summary>
    static int StableHash(string s)
    {
        var h = 0;
        foreach (var c in s) h = unchecked(h * 31 + c);
        return h & 0x7FFFFFFF;
    }

    static Brush B(string hex) { var b = (Brush)new BrushConverter().ConvertFromString(hex)!; b.Freeze(); return b; }
    public Brush IconBg => B(Colors.bg);
    public Brush IconFg => B(Colors.fg);

    public string TriggerText => M.Trigger == null ? S("Tetikleyici seçilmedi", "No trigger") : Catalog.Summarize(M.Trigger);

    public string CondText => M.Conditions.Count == 0 ? ""
        : Catalog.Summarize(M.Conditions[0]) + (M.Conditions.Count > 1 ? $"  +{M.Conditions.Count - 1}" : "");
    public Visibility CondVis => M.Conditions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string ActionText
    {
        get
        {
            if (M.Actions.Count == 0) return S("Eylem yok", "No actions");
            var first = M.Actions[0];
            var title = Catalog.Get(first.Kind)?.Title ?? first.Kind;
            var sum = Catalog.Summarize(first);
            var text = M.Actions.Count == 1 && sum.Length > 0 ? $"{title} · {sum}" : title;
            return text + (M.Actions.Count > 1 ? $"  +{M.Actions.Count - 1}" : "");
        }
    }

    bool _conflict;
    public bool Conflict { get => _conflict; set { _conflict = value; Raise(nameof(WarnText)); Raise(nameof(WarnVis)); } }

    public string WarnText => Conflict ? S("Kısayol başka uygulamada kullanılıyor", "Hotkey in use by another app")
        : !M.IsComplete ? S("Eksik", "Incomplete") : "";
    public Visibility WarnVis => WarnText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    bool _running;
    public bool IsRunning { get => _running; set { _running = value; Raise(nameof(IsRunning)); Raise(nameof(RunningVis)); Raise(nameof(RunGlyph)); Raise(nameof(RunTip)); } }
    /// <summary>Çalışırken ▶ yerine ■: tıklayınca durur (sonsuz tekrarlar için).</summary>
    public string RunGlyph => _running ? "\uE71A" : "\uE768";
    public string RunTip => _running ? S("Durdur", "Stop") : S("Şimdi çalıştır", "Run now");
    public Visibility RunningVis => _running ? Visibility.Visible : Visibility.Collapsed;

    public void Refresh() => Raise(string.Empty);

    public event PropertyChangedEventHandler? PropertyChanged;
    void Raise(string p) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(p));
}
