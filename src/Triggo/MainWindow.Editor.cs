using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Triggo.Core;
using Triggo.UI;
using static Triggo.Core.Loc;

namespace Triggo;

/// <summary>Makro düzenleyici: "BU OLUNCA → EĞER → BUNLARI YAP" akışı.</summary>
public partial class MainWindow
{
    Macro? _edit;
    bool _editNew;
    bool _suppressNav;
    bool _moreOpen;

    /// <summary>Eylem kartları (sırasıyla): çalışırken o anki adım vurgulanır.</summary>
    readonly List<Border> _actionCards = new();
    int _liveStep = -1;

    void OpenEditor(Macro m, bool isNew, bool fromTemplate = false)
    {
        if (Overlay.Visibility == Visibility.Visible) CloseDialog();
        _edit = m;
        _editNew = isNew;
        _moreOpen = m.WhenRunning != "auto" || m.CooldownSec > 0 || m.NotifyOnRun;
        NameBox.Text = m.Name;
        EnabledBox.IsChecked = m.Enabled;
        DeleteBtn.Visibility = isNew ? Visibility.Collapsed : Visibility.Visible;

        _suppressNav = true;
        NavMacros.IsChecked = true;
        _suppressNav = false;

        RenderFlow(true);
        ShowPage(EditorPage, sideways: true);

        // Yeni makroda doğrudan ilk adımı sor; şablonda eksik alanı aç
        if (isNew && m.Trigger == null)
            Delay(380, PickTrigger);
        else if (fromTemplate && FirstIncomplete(m) is { } st)
            Delay(380, () => EditStep(st.step, st.cat));
    }

    void Delay(int ms, Action a)
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); a(); };
        t.Start();
    }

    static (Step step, Cat cat)? FirstIncomplete(Macro m)
    {
        bool Missing(Step s) => Catalog.Get(s.Kind)?.Fields.Any(f => !f.Optional && f.Type is FT.Text or FT.Secret or FT.App or FT.File or FT.Hotkey && s.Get(f.Key).Length == 0) == true;
        if (m.Trigger != null && Missing(m.Trigger)) return (m.Trigger, Cat.Trigger);
        foreach (var c in m.Conditions) if (Missing(c)) return (c, Cat.Condition);
        foreach (var a in m.Actions) if (Missing(a)) return (a, Cat.Action);
        return null;
    }

    // ---------------- Akışı çiz ----------------

    void RenderFlow(bool animate = false)
    {
        if (_edit == null) return;
        var m = _edit;
        Flow.Children.Clear();
        _actionCards.Clear();

        Flow.Children.Add(SectionHeader("1", S("BU OLUNCA", "WHEN THIS HAPPENS"), S("Makroyu ne başlatsın?", "What starts the macro?"), "Trigger", false));
        if (m.Trigger == null) Flow.Children.Add(AddSlot(S("Tetikleyici seç", "Choose a trigger"), "", PickTrigger));
        else Flow.Children.Add(StepCard(m.Trigger, Cat.Trigger, 0, 1));

        Flow.Children.Add(Connector("TriggerBrush", "CondBrush"));

        Flow.Children.Add(SectionHeader("2", S("EĞER", "ONLY IF"), S("Sadece şu durumlarda çalışsın", "Run only when these are true"), "Cond", true));
        for (var i = 0; i < m.Conditions.Count; i++) Flow.Children.Add(StepCard(m.Conditions[i], Cat.Condition, i, m.Conditions.Count));
        Flow.Children.Add(AddSlot(m.Conditions.Count == 0 ? S("Koşul ekle", "Add a condition") : S("Bir koşul daha ekle", "Add another condition"), "", PickCondition));

        Flow.Children.Add(Connector("CondBrush", "ActionBrush"));

        Flow.Children.Add(SectionHeader("3", S("BUNLARI YAP", "DO THIS"),
            m.Actions.Count > 1 ? S("Adımlar yukarıdan aşağı sırayla yapılır · sürükleyerek sırala", "Steps run top to bottom · drag to reorder")
                                : S("Adımlar sırayla yapılır", "Steps run in order"), "Action", false));
        for (var i = 0; i < m.Actions.Count; i++)
        {
            if (i > 0) Flow.Children.Add(InsertGap(i));
            Flow.Children.Add(ActionRow(m.Actions[i], i, m.Actions.Count));
        }
        Flow.Children.Add(AddSlot(m.Actions.Count == 0 ? S("Eylem ekle", "Add an action") : S("Bir adım daha ekle", "Add another step"), "", () => PickAction()));

        Flow.Children.Add(MacroDetails(m));

        if (animate)
            for (var i = 0; i < Flow.Children.Count; i++) Anim.In(Flow.Children[i], 14, 0, 300, 80 + i * 30);
        if (Engine.IsRunning(m.Id) && _liveStep >= 0) HighlightStep(_liveStep);
    }

    Brush Res(string key) => (Brush)FindResource(key);

    UIElement SectionHeader(string number, string title, string sub, string color, bool optional)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 12) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());

        var badge = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15),
            Background = Res(color + "SoftBrush"), BorderBrush = Res(color + "Brush"), BorderThickness = new Thickness(1.5),
            Child = new TextBlock { Text = number, FontWeight = FontWeights.Bold, FontSize = 13, Foreground = Res(color + "Brush"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        g.Children.Add(badge);

        var text = new StackPanel { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, FontSize = 13, Foreground = Res(color + "Brush"), VerticalAlignment = VerticalAlignment.Center });
        if (optional)
            line.Children.Add(new Border
            {
                Margin = new Thickness(10, 0, 0, 0), Padding = new Thickness(7, 1, 7, 2), CornerRadius = new CornerRadius(6), Background = Res("Surface3Brush"),
                Child = new TextBlock { Text = S("opsiyonel", "optional"), FontSize = 11, Foreground = Res("SubBrush") },
            });
        text.Children.Add(line);
        text.Children.Add(new TextBlock { Text = sub, FontSize = 12.5, Foreground = Res("SubBrush"), Margin = new Thickness(0, 1, 0, 0), TextWrapping = TextWrapping.Wrap });
        Grid.SetColumn(text, 1);
        g.Children.Add(text);
        return g;
    }

    UIElement Connector(string from, string to)
    {
        var brush = new LinearGradientBrush(((SolidColorBrush)Res(from)).Color, ((SolidColorBrush)Res(to)).Color, 90) { Opacity = 0.55 };
        return new Border { Width = 2, Height = 34, Background = brush, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, 6, 0, 10), CornerRadius = new CornerRadius(1) };
    }

    UIElement AddSlot(string text, string icon, Action onClick)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Style = (Style)FindResource("Glyph"), Text = icon, FontSize = 14 });
        sp.Children.Add(new TextBlock { Text = text, Margin = new Thickness(12, 0, 0, 0), FontWeight = FontWeights.SemiBold });
        var b = new Button { Style = (Style)FindResource("AddSlot"), Content = sp, Margin = new Thickness(44, 0, 0, 0) };
        b.Click += (_, _) => onClick();
        return b;
    }

    // ---------------- Eylem satırı: numara, zaman çizgisi, sürükle-bırak ----------------

    const string DragFormat = "triggo-step";
    Point _dragFrom;
    Step? _dragStep;

    UIElement ActionRow(Step s, int index, int count)
    {
        var row = new Grid { AllowDrop = true, Background = Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition());

        // Zaman çizgisi + sıra numarası
        var rail = new Grid();
        if (count > 1)
            rail.Children.Add(new Border
            {
                Width = 2, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(14, index == 0 ? 20 : 0, 0, index == count - 1 ? 0 : -8),
                VerticalAlignment = index == count - 1 ? VerticalAlignment.Top : VerticalAlignment.Stretch,
                Height = index == count - 1 ? 22 : double.NaN, Background = Res("ActionSoftBrush"),
            });
        rail.Children.Add(new Border
        {
            Width = 26, Height = 26, CornerRadius = new CornerRadius(13), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(2, 18, 0, 0), Background = Res("SurfaceBrush"), BorderBrush = Res("ActionBrush"), BorderThickness = new Thickness(1.5),
            Child = new TextBlock { Text = (index + 1).ToString(), FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = Res("ActionBrush"),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        });
        row.Children.Add(rail);

        var card = (Border)StepCard(s, Cat.Action, index, count);
        card.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetColumn(card, 1);
        row.Children.Add(card);
        _actionCards.Add(card);

        // Bırakma çizgisi
        var drop = new Border { Height = 3, CornerRadius = new CornerRadius(2), Background = Res("AccentBrush"), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        Grid.SetColumn(drop, 1);
        row.Children.Add(drop);

        bool After(DragEventArgs e) => e.GetPosition(row).Y > row.ActualHeight / 2;
        row.DragOver += (_, e) =>
        {
            if (!e.Data.GetDataPresent(DragFormat)) { e.Effects = DragDropEffects.None; e.Handled = true; return; }
            var after = After(e);
            drop.VerticalAlignment = after ? VerticalAlignment.Bottom : VerticalAlignment.Top;
            drop.Margin = after ? new Thickness(0, 0, 0, 2) : new Thickness(0, -5, 0, 0);
            drop.Visibility = Visibility.Visible;
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        };
        row.DragLeave += (_, _) => drop.Visibility = Visibility.Collapsed;
        row.Drop += (_, e) =>
        {
            drop.Visibility = Visibility.Collapsed;
            if (e.Data.GetData(DragFormat) is not Step moved || _edit == null) return;
            var list = _edit.Actions;
            var from = list.IndexOf(moved);
            var to = list.IndexOf(s) + (After(e) ? 1 : 0);
            if (from < 0) return;
            if (from < to) to--;
            if (from == to) return;
            list.RemoveAt(from);
            list.Insert(Math.Clamp(to, 0, list.Count), moved);
            RenderFlow();
            ShowToast(F("Adım {0}. sıraya taşındı", "Step moved to position {0}", to + 1));
        };
        return row;
    }

    /// <summary>İki adımın arasına yeni adım eklemek için ince boşluk (üzerine gelince + görünür).</summary>
    UIElement InsertGap(int index)
    {
        var plus = new Button
        {
            Style = (Style)FindResource("IconBtn"), Content = "", Width = 22, Height = 22, FontSize = 10, Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(4, -4, 0, -4),
            ToolTip = S("Buraya adım ekle", "Insert a step here"),
        };
        plus.Click += (_, _) => PickAction(index);
        var gap = new Grid { Height = 14, Background = Brushes.Transparent, Margin = new Thickness(0, -6, 0, -2) };
        gap.Children.Add(plus);
        gap.MouseEnter += (_, _) => Anim.Fade(plus, 1, 120);
        gap.MouseLeave += (_, _) => Anim.Fade(plus, 0, 160);
        return gap;
    }

    UIElement StepCard(Step s, Cat cat, int index, int count)
    {
        var def = Catalog.Get(s.Kind);
        var color = cat switch { Cat.Trigger => "Trigger", Cat.Condition => "Cond", _ => "Action" };
        var off = s.GetBool("_off");

        var card = new Border { Style = (Style)FindResource("MacroCard"), Margin = new Thickness(44, 0, 0, 8), Padding = new Thickness(14, 11, 10, 11), Opacity = off ? 0.55 : 1 };
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new Border
        {
            Width = 40, Height = 40, CornerRadius = new CornerRadius(11), Background = Res(color + "SoftBrush"),
            Child = new TextBlock { Style = (Style)FindResource("Glyph"), Text = def?.Icon ?? "", FontSize = 16, Foreground = Res(color + "Brush") },
        };
        g.Children.Add(icon);

        var text = new StackPanel { Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var title = def?.Title ?? s.Kind;
        if (cat == Cat.Condition && s.Negate) title = S("DEĞİLSE · ", "NOT · ") + title;
        text.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var summary = Catalog.Summarize(s);
        var extras = StepExtras(s);
        if (extras.Length > 0) summary = summary.Length > 0 ? summary + " · " + extras : extras;
        if (summary.Length > 0)
            text.Children.Add(new TextBlock { Text = summary, FontSize = 12.5, Foreground = Res("SubBrush"), Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
        Grid.SetColumn(text, 1);
        g.Children.Add(text);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Button Btn(string glyph, string tip, Action act)
        {
            var b = new Button { Style = (Style)FindResource("IconBtn"), Content = glyph, ToolTip = tip, Width = 32, Height = 32, FontSize = 12 };
            b.Click += (_, e) => { act(); e.Handled = true; };
            buttons.Children.Add(b);
            return b;
        }

        if (cat == Cat.Action)
        {
            if (index > 0) Btn("", S("Yukarı taşı", "Move up"), () => Move(s, -1));
            if (index < count - 1) Btn("", S("Aşağı taşı", "Move down"), () => Move(s, +1));
            Btn("", S("Kopyala", "Duplicate"), () =>
            {
                _edit!.Actions.Insert(_edit.Actions.IndexOf(s) + 1, s.Clone());
                RenderFlow();
            });
        }
        if (cat == Cat.Trigger) Btn("", S("Değiştir", "Change"), PickTrigger);
        Btn("", S("Kaldır", "Remove"), () => RemoveStep(s, cat));
        if (cat == Cat.Action && count > 1)
        {
            // Sürükleme tutamağı
            var grip = new TextBlock
            {
                Style = (Style)FindResource("Glyph"), Text = "", FontSize = 14, Foreground = Res("FaintBrush"), Cursor = Cursors.SizeAll,
                Margin = new Thickness(6, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = S("Sürükleyerek sırala", "Drag to reorder"),
                Background = Brushes.Transparent, Padding = new Thickness(4, 8, 4, 8),
            };
            grip.PreviewMouseLeftButtonDown += (_, e) => { _dragFrom = e.GetPosition(this); _dragStep = s; e.Handled = true; };
            grip.PreviewMouseMove += (_, e) =>
            {
                if (_dragStep != s || e.LeftButton != MouseButtonState.Pressed) return;
                var p = e.GetPosition(this);
                if (Math.Abs(p.Y - _dragFrom.Y) < 4 && Math.Abs(p.X - _dragFrom.X) < 4) return;
                _dragStep = null;
                card.Opacity = 0.4;
                DragDrop.DoDragDrop(card, new DataObject(DragFormat, s), DragDropEffects.Move);
                card.Opacity = off ? 0.55 : 1;
            };
            grip.PreviewMouseLeftButtonUp += (_, _) => _dragStep = null;
            buttons.Children.Add(grip);
        }
        Grid.SetColumn(buttons, 2);
        g.Children.Add(buttons);

        card.Child = g;
        card.MouseLeftButtonUp += (_, e) => { if (!e.Handled) EditStep(s, cat); };
        return card;
    }

    /// <summary>Adımın ayrıntılı ortak ayarlarını kısaca yazar: "1 sn sonra · hata olursa devam".</summary>
    static string StepExtras(Step s)
    {
        var parts = new List<string>();
        if (s.GetBool("_off")) parts.Add(S("atlanıyor", "skipped"));
        if (double.TryParse(s.Get("_delay"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) && d > 0)
            parts.Add(F("{0} sn sonra", "after {0} s", s.Get("_delay")));
        if (s.Get("_err") == "continue") parts.Add(S("hata olursa devam", "continues on error"));
        return string.Join(" · ", parts);
    }

    void Move(Step s, int dir)
    {
        var list = _edit!.Actions;
        var i = list.IndexOf(s);
        var j = i + dir;
        if (i < 0 || j < 0 || j >= list.Count) return;
        (list[i], list[j]) = (list[j], list[i]);
        RenderFlow();
    }

    void RemoveStep(Step s, Cat cat)
    {
        switch (cat)
        {
            case Cat.Trigger: _edit!.Trigger = null; break;
            case Cat.Condition: _edit!.Conditions.Remove(s); break;
            default: _edit!.Actions.Remove(s); break;
        }
        RenderFlow();
    }

    // ---------------- Çalışırken adımı vurgula ----------------

    void OnStepChanged(Guid id, int index)
    {
        if (_edit?.Id != id) return;
        _liveStep = index;
        HighlightStep(index);
    }

    void HighlightStep(int index)
    {
        for (var i = 0; i < _actionCards.Count; i++)
        {
            var c = _actionCards[i];
            if (i == index)
            {
                c.BorderBrush = Res("ActionBrush");
                c.BorderThickness = new Thickness(2);
                c.Background = Res("ActionSoftBrush");
                c.BringIntoView();
            }
            else
            {
                c.ClearValue(Border.BorderBrushProperty);
                c.ClearValue(Border.BorderThicknessProperty);
                c.ClearValue(Border.BackgroundProperty);
            }
        }
    }

    void ClearLiveStep(Guid id)
    {
        if (_edit?.Id != id) return;
        _liveStep = -1;
        HighlightStep(-1);
    }

    // ---------------- Makronun ayrıntılı ayarları ----------------

    UIElement MacroDetails(Macro m)
    {
        var body = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };

        body.Children.Add(DetailRow(S("Zaten çalışırken tekrar tetiklenirse", "If triggered while already running"),
            S("Örn. tekrar eden bir makroyu aynı tuşla durdurmak için “Durdur”.", "e.g. “Stop” to end a repeating macro with the same key."),
            ChoiceBox(new[]
            {
                ("auto", S("Otomatik", "Automatic")), ("ignore", S("Yok say", "Ignore")),
                ("stop", S("Durdur", "Stop")), ("restart", S("Baştan başlat", "Restart")),
            }, m.WhenRunning, v => m.WhenRunning = v)));

        var cd = new TextBox { Text = m.CooldownSec.ToString(), Width = 90 };
        cd.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        cd.TextChanged += (_, _) => m.CooldownSec = int.TryParse(cd.Text, out var v) ? Math.Clamp(v, 0, 86400) : 0;
        body.Children.Add(DetailRow(S("İki çalışma arasında en az (sn)", "Minimum seconds between runs"),
            S("Tetikleyici çok sık gelirse makro bu süre dolmadan tekrar çalışmaz. 0 = sınır yok.", "If the trigger fires too often, the macro waits this long. 0 = no limit."), cd));

        var notify = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = m.NotifyOnRun };
        notify.Click += (_, _) => m.NotifyOnRun = notify.IsChecked == true;
        body.Children.Add(DetailRow(S("Çalışınca bildirim göster", "Notify when it runs"),
            S("Köşede kısa bir mesaj: makronun gerçekten çalıştığını görürsün.", "A short message in the corner so you see it ran."), notify));

        var exp = MoreToggle(S("Daha fazla ayar", "More settings"), body, _moreOpen, open => _moreOpen = open);
        ((FrameworkElement)exp).Margin = new Thickness(0, 22, 0, 0);
        return exp;
    }

    FrameworkElement DetailRow(string title, string desc, FrameworkElement control)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        t.Children.Add(new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        t.Children.Add(new TextBlock { Text = desc, FontSize = 12, Foreground = Res("SubBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        g.Children.Add(t);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }

    ComboBox ChoiceBox((string value, string label)[] options, string current, Action<string> changed)
    {
        var cb = new ComboBox { Width = 180 };
        foreach (var (v, l) in options)
        {
            var item = new ComboBoxItem { Content = l, Tag = v };
            cb.Items.Add(item);
            if (v == current) cb.SelectedItem = item;
        }
        if (cb.SelectedIndex < 0) cb.SelectedIndex = 0;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem i) changed((string)i.Tag); };
        return cb;
    }

    /// <summary>
    /// "⌄ Daha fazla" açılır bölümü: başlığa basınca içerik kayarak açılır, ok döner.
    /// Arayüzün her yerinde aynı görünüm: sade kalsın, ayrıntı isteyen açsın.
    /// </summary>
    FrameworkElement MoreToggle(string title, FrameworkElement content, bool open, Action<bool>? changed = null, string? badge = null)
    {
        var root = new StackPanel();
        var chevron = new TextBlock
        {
            Style = (Style)FindResource("Glyph"), Text = "", FontSize = 11, Foreground = Res("AccentBrush"),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(open ? 180 : 0), VerticalAlignment = VerticalAlignment.Center,
        };
        var head = new StackPanel { Orientation = Orientation.Horizontal };
        head.Children.Add(chevron);
        head.Children.Add(new TextBlock { Text = title, Margin = new Thickness(10, 0, 0, 0), FontWeight = FontWeights.SemiBold, Foreground = Res("AccentBrush"), VerticalAlignment = VerticalAlignment.Center });
        if (badge != null)
            head.Children.Add(new Border
            {
                Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(7, 1, 7, 2), CornerRadius = new CornerRadius(8), Background = Res("AccentSoftBrush"), VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = badge, FontSize = 11, Foreground = Res("AccentBrush") },
            });
        var btn = new Button { Style = (Style)FindResource("Ghost"), Content = head, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(12, 7, 14, 7), BorderThickness = new Thickness(0) };
        root.Children.Add(btn);
        content.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        content.Margin = new Thickness(content.Margin.Left, content.Margin.Top + 8, content.Margin.Right, content.Margin.Bottom);
        root.Children.Add(content);
        btn.Click += (_, _) =>
        {
            open = !open;
            chevron.RenderTransform.BeginAnimation(RotateTransform.AngleProperty,
                new System.Windows.Media.Animation.DoubleAnimation(open ? 180 : 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new System.Windows.Media.Animation.CubicEase() });
            content.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open) Anim.In(content, -8, 0, 240);
            changed?.Invoke(open);
        };
        return root;
    }

    // ---------------- Adım seç / düzenle ----------------

    void PickTrigger() => OpenPicker(Cat.Trigger, def => AfterPick(def, s => _edit!.Trigger = s));
    void PickCondition() => OpenPicker(Cat.Condition, def => AfterPick(def, s => _edit!.Conditions.Add(s)));

    /// <summary>Eylem seç; <paramref name="at"/> verilirse o sıraya eklenir (araya ekleme).</summary>
    void PickAction(int? at = null) => OpenPicker(Cat.Action, def => AfterPick(def, s =>
    {
        if (at is { } i && i >= 0 && i <= _edit!.Actions.Count) _edit.Actions.Insert(i, s);
        else _edit!.Actions.Add(s);
    }));

    void AfterPick(StepDef def, Action<Step> add)
    {
        var step = def.NewStep();
        if (def.Fields.Length == 0 && def.Cat != Cat.Condition)
        {
            add(step);
            CloseDialog();
            RenderFlow();
            return;
        }
        OpenForm(def, step, true, s => { add(s); RenderFlow(); });
    }

    void EditStep(Step s, Cat cat)
    {
        var def = Catalog.Get(s.Kind);
        if (def == null) return;
        if (def.Fields.Length == 0 && cat == Cat.Trigger)
        {
            ShowToast(S("Bu adımın ayarlanacak bir şeyi yok.", "Nothing to configure for this step."));
            return;
        }
        OpenForm(def, s.Clone(), false, edited =>
        {
            switch (cat)
            {
                case Cat.Trigger: _edit!.Trigger = edited; break;
                case Cat.Condition: { var i = _edit!.Conditions.IndexOf(s); if (i >= 0) _edit.Conditions[i] = edited; break; }
                default: { var i = _edit!.Actions.IndexOf(s); if (i >= 0) _edit.Actions[i] = edited; break; }
            }
            RenderFlow();
        });
    }

    // ---------------- Kaydet / geri / dene / sil ----------------

    /// <summary>Düzenleyicideki makroyu kaydeder. Tamamen boş yeni makro kaydedilmez.</summary>
    bool SaveEditor(bool toast)
    {
        if (_edit == null) return false;
        _edit.Name = NameBox.Text.Trim();
        _edit.Enabled = EnabledBox.IsChecked == true;
        var empty = _edit.Trigger == null && _edit.Actions.Count == 0 && _edit.Conditions.Count == 0;
        if (empty && _editNew) return false;
        if (_edit.Name.Length == 0) _edit.Name = AutoName(_edit);
        NameBox.Text = _edit.Name;
        Store.Upsert(_edit.Clone());
        _editNew = false;
        DeleteBtn.Visibility = Visibility.Visible;
        if (toast)
            ShowToast(_edit.IsComplete ? SavedText(_edit)
                : S("Kaydedildi — çalışması için bir tetikleyici ve eylem ekle", "Saved — add a trigger and an action to make it run"), !_edit.IsComplete);
        return true;
    }

    static string SavedText(Macro m) => m.Trigger?.Kind switch
    {
        "shortcut" => m.Trigger.Get("place", "desktop") == "start"
            ? S("Kaydedildi · Başlat menüsüne simge kondu", "Saved · icon added to the Start menu")
            : S("Kaydedildi · masaüstüne simge kondu", "Saved · icon added to the desktop"),
        "voice" when !Store.Settings.VoiceEnabled => S("Kaydedildi · sesli komutları Ayarlar'dan açmayı unutma", "Saved · remember to turn on voice commands in Settings"),
        _ => S("Kaydedildi", "Saved"),
    };

    static string AutoName(Macro m)
    {
        var a = m.Actions.FirstOrDefault();
        if (a != null) return Catalog.Get(a.Kind)?.Title ?? S("Yeni makro", "New macro");
        return m.Trigger != null ? Catalog.Summarize(m.Trigger) : S("Yeni makro", "New macro");
    }

    void LeaveEditor()
    {
        _edit = null;
        _animateCards = true;
        RefreshList();
        ShowPage(MacrosPage);
    }

    void Back_Click(object s, RoutedEventArgs e) { SaveEditor(false); LeaveEditor(); }

    void Save_Click(object s, RoutedEventArgs e)
    {
        if (_edit == null) return;
        var wasComplete = _edit.IsComplete;
        if (!SaveEditor(true)) { ShowToast(S("Kaydedilecek bir şey yok", "Nothing to save"), true); return; }
        if (wasComplete) LeaveEditor();
    }

    void Test_Click(object s, RoutedEventArgs e)
    {
        if (_edit == null) return;
        _edit.Name = NameBox.Text.Trim();
        RunFromUi(_edit.Clone());
    }

    void Delete_Click(object s, RoutedEventArgs e)
    {
        if (_edit == null) return;
        var id = _edit.Id;
        var name = string.IsNullOrWhiteSpace(NameBox.Text) ? S("bu makro", "this macro") : $"“{NameBox.Text.Trim()}”";
        Confirm(S("Makro silinsin mi?", "Delete macro?"), F("{0} kalıcı olarak silinecek.", "{0} will be permanently deleted.", name),
            S("Sil", "Delete"), () =>
            {
                Store.Delete(id);
                LeaveEditor();
                ShowToast(S("Silindi", "Deleted"));
            });
    }
}
