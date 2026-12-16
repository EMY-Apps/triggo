using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;
using Triggo.Core;

namespace Triggo.UI;

/// <summary>
/// Tıklayıp tuşlara basınca kaydeder: "Ctrl + Alt + P", tek başına "Q", aynı anda basılan "A + E",
/// istenen kadar tuş. Tuşların hepsi bırakılınca kayıt biter; sonraki basış yeni kayıt başlatır.
/// Manual=true ise elle yazılır.
/// </summary>
public sealed class HotkeyBox : TextBox
{
    bool _manual;
    readonly string _placeholder;
    readonly List<Key> _combo = new();   // bu turda basılan tuşlar (basılış sırasıyla)
    readonly HashSet<Key> _down = new(); // şu an basılı olanlar

    static readonly string[] ModOrder = { "Ctrl", "Alt", "Shift", "Win" };

    public HotkeyBox(string placeholder)
    {
        _placeholder = placeholder;
        // Alt sınıflara örtük TextBox stili uygulanmaz: temadaki kutu görünümünü açıkça al
        SetResourceReference(StyleProperty, typeof(TextBox));
        Tag = placeholder;
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        Cursor = Cursors.Hand;
        FontWeight = System.Windows.FontWeights.SemiBold;
    }

    public bool Manual
    {
        get => _manual;
        set
        {
            _manual = value;
            IsReadOnly = !value;
            Cursor = value ? Cursors.IBeam : Cursors.Hand;
            Tag = value ? Loc.S("Örn. Ctrl + Shift + Esc  ya da  A + E", "e.g. Ctrl + Shift + Esc  or  A + E") : _placeholder;
        }
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        if (_manual) return;
        App.Triggers.Suspend(); // kendi kısayollarımız kaydı engellemesin
        _combo.Clear();
        _down.Clear();
        Tag = Loc.S("Şimdi tuşlara bas… (birden çok tuşa aynı anda basabilirsin)", "Press the keys now… (several at once is fine)");
    }

    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnLostKeyboardFocus(e);
        if (!_manual) { App.Triggers.Resume(); Tag = _placeholder; }
        if (Text.EndsWith("…")) Text = "";
        _down.Clear();
    }

    static Key Real(KeyEventArgs e) =>
        e.Key == Key.System ? e.SystemKey : e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (_manual) { base.OnPreviewKeyDown(e); return; }
        e.Handled = true;
        var key = Real(e);
        if (key == Key.None) return;
        if (_down.Count == 0 && !e.IsRepeat) _combo.Clear(); // tüm tuşlar bırakılmıştı: yeni kayıt
        _down.Add(key);
        if (!_combo.Contains(key)) _combo.Add(key);
        Show();
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (_manual) { base.OnPreviewKeyUp(e); return; }
        e.Handled = true;
        var key = Real(e);
        // Bazı tuşlar (Print Screen gibi) sadece bırakılınca haber verir
        if (key != Key.None && !_combo.Contains(key))
        {
            if (_down.Count == 0) _combo.Clear();
            _combo.Add(key);
        }
        _down.Remove(key);
        _down.RemoveWhere(k => !Keyboard.IsKeyDown(k)); // kaçırılan bırakışlar
        Show();
    }

    void Show()
    {
        var names = _combo.Select(InputSim.KeyName).Distinct().ToList();
        var mods = ModOrder.Where(names.Contains).ToList();
        var main = names.Where(n => !ModOrder.Contains(n)).ToList();
        var parts = mods.Concat(main).ToList();
        Text = main.Count == 0 ? string.Join(" + ", parts) + " + …" : string.Join(" + ", parts);
        CaretIndex = Text.Length;
    }
}
