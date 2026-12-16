using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Triggo.Core;
using Triggo.UI;
using static Triggo.Core.Loc;

namespace Triggo;

/// <summary>Ortadaki açılır pencere: adım seçici, adım ayarları ve onay soruları.</summary>
public partial class MainWindow
{
    Func<bool>? _dlgOk;
    int _dlgGen;

    void OpenDialog(string icon, string color, string title, string sub, UIElement body, bool footer, string? okText = null, bool danger = false)
    {
        _dlgGen++;
        DlgIcon.Text = icon;
        DlgIcon.Foreground = Res(color + "Brush");
        DlgIconBox.Background = Res(color + "SoftBrush");
        DlgTitle.Text = title;
        DlgSub.Text = sub;
        DlgSub.Visibility = sub.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        DlgBody.Content = body;
        DlgFooter.Visibility = footer ? Visibility.Visible : Visibility.Collapsed;
        DlgOk.Content = okText ?? S("Tamam", "Done");
        DlgOk.Style = (Style)FindResource(danger ? "Danger" : "Primary");
        DlgScroll.ScrollToTop();

        if (Overlay.Visibility != Visibility.Visible || Dialog.Opacity < 0.5)
        {
            Overlay.Visibility = Visibility.Visible;
            Dim.Opacity = 0;
            Anim.Fade(Dim, 1, 220);
            Anim.Pop(Dialog, true);
        }
        else Anim.In(body, 0, 36, 260); // seçiciden forma geçiş: içerik kayar
    }

    void CloseDialog()
    {
        _dlgOk = null;
        var gen = ++_dlgGen;
        App.Triggers.Resume();
        Anim.Fade(Dim, 0, 180);
        Anim.Pop(Dialog, false, () =>
        {
            if (gen != _dlgGen) return;
            Overlay.Visibility = Visibility.Collapsed;
            DlgBody.Content = null;
        });
    }

    void DlgOk_Click(object s, RoutedEventArgs e)
    {
        var fn = _dlgOk;
        if (fn == null || fn()) CloseDialog();
    }

    void DlgCancel_Click(object s, RoutedEventArgs e) => CloseDialog();
    void Dim_Click(object s, MouseButtonEventArgs e) => CloseDialog();

    void Confirm(string title, string text, string okText, Action onYes)
    {
        var body = new TextBlock { Text = text, Style = (Style)FindResource("Sub"), FontSize = 14, Margin = new Thickness(0, 0, 0, 8) };
        OpenDialog("", "Danger", title, "", body, true, okText, danger: true);
        _dlgOk = () => { onYes(); return true; };
    }

    // ---------------- Adım seçici ----------------

    void OpenPicker(Cat cat, Action<StepDef> chosen)
    {
        var (title, sub, icon, color) = cat switch
        {
            Cat.Trigger => (S("Ne olunca?", "When should it run?"), S("Makroyu başlatacak olayı seç", "Pick what starts the macro"), "", "Trigger"),
            Cat.Condition => (S("Hangi durumda?", "Under which condition?"), S("Koşul sağlanmazsa makro çalışmaz", "If it's not true, the macro won't run"), "", "Cond"),
            _ => (S("Ne yapılsın?", "What should happen?"), S("Bir adım seç — sonra istediğin kadar ekleyebilirsin", "Pick a step — you can add as many as you like"), "", "Action"),
        };

        var panel = new StackPanel();
        var search = new TextBox { Tag = S("Ara… (gelişmiş adımlar da çıkar)", "Search… (includes advanced steps)"), Margin = new Thickness(0, 0, 10, 14) };
        var tiles = new List<(Button b, StepDef d)>();
        var groups = new List<PickerGroup>();
        PickerGroup? cur = null;

        foreach (var def in Catalog.Of(cat))
        {
            if (cur == null || def.Group != cur.Name)
            {
                cur = new PickerGroup(def.Group);
                cur.Header = new TextBlock
                {
                    Text = cur.Name.ToUpper(Loc.Culture), Style = (Style)FindResource("Label"), FontSize = 11.5,
                    Foreground = Res("FaintBrush"), Margin = new Thickness(2, groups.Count == 0 ? 0 : 8, 0, 8),
                    Visibility = cur.Name.Length == 0 ? Visibility.Collapsed : Visibility.Visible,
                };
                panel.Children.Add(cur.Header);
                panel.Children.Add(cur.Basic);
                panel.Children.Add(cur.Toggle);
                panel.Children.Add(cur.More);
                groups.Add(cur);
            }
            var wrap = def.Advanced ? cur.More : cur.Basic;

            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.Children.Add(new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(11), Background = Res(color + "SoftBrush"), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Style = (Style)FindResource("Glyph"), Text = def.Icon, FontSize = 16, Foreground = Res(color + "Brush") },
            });
            var t = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            t.Children.Add(new TextBlock { Text = def.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            t.Children.Add(new TextBlock { Text = def.Desc, FontSize = 12, Foreground = Res("SubBrush"), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(t, 1);
            g.Children.Add(t);

            var b = new Button { Style = (Style)FindResource("Tile"), Content = g, Width = 322, MinHeight = 74, Margin = new Thickness(0, 0, 10, 10) };
            var d = def;
            b.Click += (_, _) => chosen(d);
            wrap.Children.Add(b);
            tiles.Add((b, def));
        }

        // Her grubun "⌄ N daha" oku: gelişmiş adımları açar / kapatır
        foreach (var g in groups)
        {
            var n = g.More.Children.Count;
            if (n == 0) { g.Toggle.Visibility = Visibility.Collapsed; g.More.Visibility = Visibility.Collapsed; continue; }
            var grp = g;
            g.More.Visibility = Visibility.Collapsed;
            g.SetToggle(Res("AccentBrush"), (Style)FindResource("Glyph"), (Style)FindResource("Ghost"),
                F("{0} gelişmiş seçenek daha", "{0} more advanced options", n), S("Gelişmiş seçenekleri gizle", "Hide advanced options"));
            g.Toggle.Click += (_, _) =>
            {
                grp.Open = !grp.Open;
                grp.Refresh();
                grp.More.Visibility = grp.Open ? Visibility.Visible : Visibility.Collapsed;
                if (grp.Open) for (var i = 0; i < grp.More.Children.Count; i++) Anim.In(grp.More.Children[i], 10, 0, 240, i * 25);
            };
        }

        search.TextChanged += (_, _) =>
        {
            var q = search.Text.Trim();
            foreach (var (b, d) in tiles)
                b.Visibility = q.Length == 0 || d.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                               || d.Desc.Contains(q, StringComparison.CurrentCultureIgnoreCase) ? Visibility.Visible : Visibility.Collapsed;
            // Ararken başlıklar ve oklar gizlensin, gelişmişler dahil sonuçlar tek liste gibi görünsün
            foreach (var g in groups)
            {
                bool Any(WrapPanel w) => w.Children.Cast<UIElement>().Any(c => c.Visibility == Visibility.Visible);
                g.Header.Visibility = q.Length == 0 && g.Name.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
                g.Basic.Visibility = Any(g.Basic) ? Visibility.Visible : Visibility.Collapsed;
                var hasMore = g.More.Children.Count > 0;
                g.Toggle.Visibility = q.Length == 0 && hasMore ? Visibility.Visible : Visibility.Collapsed;
                g.More.Visibility = hasMore && (q.Length > 0 ? Any(g.More) : g.Open) ? Visibility.Visible : Visibility.Collapsed;
            }
        };
        search.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            var first = tiles.FirstOrDefault(x => x.b.Visibility == Visibility.Visible);
            if (first.d != null) chosen(first.d);
        };

        panel.Children.Insert(0, search);
        OpenDialog(icon, color, title, sub, panel, false);
        var shown = tiles.Where(t => !t.d.Advanced).ToList();
        for (var i = 0; i < shown.Count; i++) Anim.In(shown[i].b, 12, 0, 260, 60 + i * 22);
        Dispatcher.BeginInvoke(() => search.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    // ---------------- Adım ayar formu ----------------

    void OpenForm(StepDef def, Step step, bool isNew, Action<Step> onOk)
    {
        var color = def.Cat switch { Cat.Trigger => "Trigger", Cat.Condition => "Cond", _ => "Action" };
        var body = new StackPanel { Margin = new Thickness(0, 4, 6, 0) };
        var commits = new List<Func<string?>>();
        var controls = new Dictionary<string, Control>();

        var advanced = new StackPanel();
        var all = def.Fields.Concat(Catalog.CommonFields(def.Cat)).ToList();
        foreach (var f in all)
        {
            var (ui, commit, ctrl) = BuildField(f, step);
            (f.Advanced ? advanced : body).Children.Add(ui);
            commits.Add(commit);
            if (ctrl != null) controls[f.Key] = ctrl;

            if (def.Kind == "clickText" && f.Key == "text")
                body.Children.Add(ScreenPickButton(S("Ekranda göster — yazıyı ve uygulamayı otomatik doldur", "Point at it on screen — fill text and app automatically"), async () =>
                {
                    var p = await PickPoint();
                    if (p is not { } pt) return;
                    var (name, app) = await Task.Run(() => TextFinder.ElementAt(pt.x, pt.y));
                    if (name.Length == 0) { ShowToast(S("Bu noktada okunabilir bir yazı yok; yazıyı elle gir (OCR yine de bulabilir).", "No readable text there; type it manually (OCR may still find it)."), true); }
                    else if (controls.TryGetValue("text", out var tb)) ((TextBox)tb).Text = name;
                    if (app.Length > 0 && controls.TryGetValue("app", out var cb)) ((ComboBox)cb).Text = app;
                }));
        }

        if (advanced.Children.Count > 0)
        {
            // Değiştirilmiş bir ayrıntı varsa bölüm açık gelsin: kullanıcı neyi özelleştirdiğini görsün
            var customized = all.Where(f => f.Advanced).Any(f => step.Args.TryGetValue(f.Key, out var v) && v.Length > 0 && v != f.Default);
            var more = MoreToggle(S("Daha fazla seçenek", "More options"), advanced, customized, badge: customized ? S("değiştirildi", "customized") : null);
            more.Margin = new Thickness(0, -6, 0, 14);
            ((FrameworkElement)((Panel)more).Children[0]).Margin = new Thickness(-12, 0, 0, 0); // ok, alan başlıklarıyla hizalı
            body.Children.Add(more);
        }

        if (def.Cat == Cat.Condition)
        {
            var neg = new CheckBox
            {
                Style = (Style)FindResource("Switch"), IsChecked = step.Negate, Margin = new Thickness(0, 6, 0, 8),
                Content = new TextBlock { Text = S("Tersine çevir — bu durum DOĞRU DEĞİLSE çalışsın", "Invert — run when this is NOT true"), TextWrapping = TextWrapping.Wrap },
            };
            body.Children.Add(neg);
            commits.Add(() => { step.Negate = neg.IsChecked == true; return null; });
        }

        _ = isNew;
        OpenDialog(def.Icon, color, def.Title, def.Desc, body, true, isNew ? S("Ekle", "Add") : S("Kaydet", "Save"));
        _dlgOk = () =>
        {
            foreach (var c in commits)
            {
                var err = c();
                if (err != null) { ShowToast(err, true); Anim.Shake(Dialog); return false; }
            }
            // Varsayılanda bırakılan ortak ayarları kaydetme: makro dosyası sade kalsın
            foreach (var f in Catalog.CommonFields(def.Cat))
                if (step.Args.TryGetValue(f.Key, out var v) && (v == f.Default || v.Length == 0)) step.Args.Remove(f.Key);
            onOk(step);
            return true;
        };

        // İlk kutuya odaklan (kısayol kutusu hariç: odaklanınca kayda başlar)
        Dispatcher.BeginInvoke(() =>
        {
            var first = controls.Values.FirstOrDefault(c => c is TextBox and not HotkeyBox || c is PasswordBox);
            first?.Focus();
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    UIElement ScreenPickButton(string text, Func<Task> onClick)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Style = (Style)FindResource("Glyph"), Text = "", FontSize = 13, Foreground = Res("AccentBrush") });
        sp.Children.Add(new TextBlock { Text = text, Margin = new Thickness(10, 0, 0, 0) });
        var b = new Button { Style = (Style)FindResource("Ghost"), Content = sp, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, -6, 0, 18), Padding = new Thickness(14, 8, 14, 8) };
        b.Click += async (_, _) => await onClick();
        return b;
    }

    async Task<(int x, int y)?> PickPoint()
    {
        var prev = WindowState;
        WindowState = WindowState.Minimized;
        await Task.Delay(280);
        var r = await PointPicker.Pick();
        WindowState = prev == WindowState.Minimized ? WindowState.Normal : prev;
        Activate();
        return r;
    }

    /// <summary>Bir alan için uygun kontrolü oluşturur. Dönen "commit" değeri adıma yazar; hata varsa mesaj döner.</summary>
    (UIElement ui, Func<string?> commit, Control? ctrl) BuildField(Field f, Step step)
    {
        var wrap = new StackPanel { Margin = new Thickness(0, 0, 0, 18) };
        if (f.Type != FT.Bool) wrap.Children.Add(new TextBlock { Text = f.Label, Style = (Style)FindResource("Label") });
        var val = step.Get(f.Key, f.Default);
        string? Required(string v) => !f.Optional && string.IsNullOrWhiteSpace(v) ? F("“{0}” boş bırakılamaz", "“{0}” is required", f.Label) : null;
        void Hint(string text) => wrap.Children.Add(new TextBlock { Text = text, FontSize = 12, Foreground = Res("FaintBrush"), Margin = new Thickness(2, 7, 0, 0), TextWrapping = TextWrapping.Wrap });
        Func<string?> commit;
        Control? ctrl;

        switch (f.Type)
        {
            case FT.Multi:
            {
                var tb = new TextBox
                {
                    Text = val, AcceptsReturn = true, AcceptsTab = true, TextWrapping = TextWrapping.Wrap, Height = 120,
                    VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(12, 10, 12, 10),
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                };
                wrap.Children.Add(tb);
                if (f.Hint != null) Hint(f.Hint);
                ctrl = tb;
                commit = () => { var v = tb.Text.TrimEnd(); var e = Required(v); if (e == null) step.Args[f.Key] = v; return e; };
                break;
            }
            case FT.Secret:
            {
                var has = val.Length > 0;
                var pb = new PasswordBox();
                wrap.Children.Add(pb);
                Hint(has ? S("🔒 Kayıtlı şifre korunuyor. Değiştirmek istersen yenisini yaz, yoksa boş bırak.", "🔒 A password is saved. Type a new one to replace it, or leave empty.")
                         : S("🔒 Şifren Windows tarafından sadece senin hesabın için şifrelenir; dosyada düz yazı olarak durmaz.", "🔒 Encrypted by Windows for your account only; never stored as plain text."));
                ctrl = pb;
                commit = () =>
                {
                    if (pb.Password.Length > 0) { step.Args[f.Key] = Secret.Protect(pb.Password); return null; }
                    return has ? null : S("Şifre boş bırakılamaz", "Password is required");
                };
                break;
            }
            case FT.Hotkey:
            {
                var hb = new HotkeyBox(f.Hint ?? S("Tıkla ve tuşlara bas", "Click and press the keys")) { Text = val };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(hb);
                var manual = new Button { Style = (Style)FindResource("IconBtn"), Content = "", Width = 40, Height = 40, Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = S("Elle yaz (ör. Alt + Tab gibi yakalanamayan tuşlar için)", "Type manually (for keys like Alt + Tab)") };
                manual.Click += (_, _) => { hb.Manual = !hb.Manual; hb.Focus(); hb.CaretIndex = hb.Text.Length; };
                Grid.SetColumn(manual, 1);
                row.Children.Add(manual);
                wrap.Children.Add(row);
                ctrl = hb;
                commit = () =>
                {
                    var v = hb.Text.Trim();
                    if (v.EndsWith("…")) v = "";
                    var e = Required(v);
                    if (e != null) return e;
                    var trigger = step.Kind == "hotkey";
                    if (trigger && v.Contains(',') && v.Trim() != ",")
                        return S("Burada tek bir tuş grubu olmalı (virgül yok). Ör. A + E", "Use a single key group here (no commas), e.g. A + E");
                    foreach (var part in trigger ? new[] { v } : v.Split(',', StringSplitOptions.RemoveEmptyEntries))
                    {
                        var keys = InputSim.ParseKeys(part);
                        if (keys.Count == 0) return F("“{0}” anlaşılamadı", "“{0}” isn't a known key", part.Trim());
                        if (trigger && InputSim.MainKeyCount(keys) == 0)
                            return S("Ctrl / Alt / Shift / Win'in yanına en az bir tuş daha ekle", "Add at least one key next to Ctrl / Alt / Shift / Win");
                    }
                    step.Args[f.Key] = v;
                    return null;
                };
                break;
            }
            case FT.Number:
            {
                var tb = new TextBox { Text = val, Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
                tb.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(c => char.IsDigit(c) || c is ',' or '.');
                wrap.Children.Add(tb);
                ctrl = tb;
                commit = () =>
                {
                    var v = tb.Text.Trim().Replace(',', '.');
                    if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n < 0)
                        return F("“{0}” için bir sayı gir", "Enter a number for “{0}”", f.Label);
                    step.Args[f.Key] = v;
                    return null;
                };
                break;
            }
            case FT.Choice:
            {
                var cb = new ComboBox();
                foreach (var o in f.Options ?? Array.Empty<Opt>())
                {
                    var item = new ComboBoxItem { Content = o.Label, Tag = o.Value };
                    cb.Items.Add(item);
                    if (o.Value == val) cb.SelectedItem = item;
                }
                if (cb.SelectedIndex < 0 && cb.Items.Count > 0) cb.SelectedIndex = 0;
                wrap.Children.Add(cb);
                ctrl = cb;
                commit = () => { step.Args[f.Key] = (cb.SelectedItem as ComboBoxItem)?.Tag as string ?? ""; return null; };
                break;
            }
            case FT.App:
            {
                var cb = new ComboBox { IsEditable = true, Text = val, Tag = S("Uygulamanın adı: listeden seç ya da yaz", "App name: pick from the list or type it") };
                foreach (var name in RunningApps()) cb.Items.Add(name);
                cb.Text = val;
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(cb);
                var pick = new Button { Style = (Style)FindResource("IconBtn"), Content = "", Width = 40, Height = 40, Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = S("Ekrandaki pencereyi göstererek seç", "Pick by pointing at its window") };
                pick.Click += async (_, _) =>
                {
                    var p = await PickPoint();
                    if (p is not { } pt) return;
                    var (_, app) = await Task.Run(() => TextFinder.ElementAt(pt.x, pt.y));
                    if (app.Length > 0) cb.Text = app;
                };
                Grid.SetColumn(pick, 1);
                row.Children.Add(pick);
                var browse = new Button { Style = (Style)FindResource("IconBtn"), Content = "", Width = 40, Height = 40, Margin = new Thickness(4, 0, 0, 0),
                    ToolTip = S("Programı bilgisayarda bul", "Browse for the program") };
                browse.Click += (_, _) => { var file = BrowseFile(true); if (file != null) cb.Text = Engine.NormalizeApp(file); };
                Grid.SetColumn(browse, 2);
                row.Children.Add(browse);
                wrap.Children.Add(row);
                Hint(S("Listeden seç, adını yaz ya da 👆 ile ekrandaki penceresini göster.", "Choose from the list, type its name, or point at its window with 👆."));
                ctrl = cb;
                commit = () => { var v = Engine.NormalizeApp(cb.Text); var e = Required(v); if (e == null) step.Args[f.Key] = v; return e; };
                break;
            }
            case FT.File:
            {
                var tb = new TextBox { Text = val, Tag = f.Hint ?? "" };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(tb);
                var browse = new Button { Style = (Style)FindResource("Ghost"), Content = S("Gözat…", "Browse…"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 8, 14, 8) };
                browse.Click += (_, _) => { var file = BrowseFile(false); if (file != null) tb.Text = file; };
                Grid.SetColumn(browse, 1);
                row.Children.Add(browse);
                wrap.Children.Add(row);
                ctrl = tb;
                commit = () => { var v = tb.Text.Trim().Trim('"'); var e = Required(v); if (e == null) step.Args[f.Key] = v; return e; };
                break;
            }
            case FT.Folder:
            {
                var tb = new TextBox { Text = val, Tag = f.Hint ?? S(@"Örn. C:\Users\sen\Downloads", @"e.g. C:\Users\you\Downloads") };
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition());
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(tb);
                var browse = new Button { Style = (Style)FindResource("Ghost"), Content = S("Seç…", "Choose…"), Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 8, 14, 8) };
                browse.Click += (_, _) =>
                {
                    var dlg = new Microsoft.Win32.OpenFolderDialog();
                    if (System.IO.Directory.Exists(tb.Text.Trim())) dlg.InitialDirectory = tb.Text.Trim();
                    if (dlg.ShowDialog() == true) tb.Text = dlg.FolderName;
                };
                Grid.SetColumn(browse, 1);
                row.Children.Add(browse);
                wrap.Children.Add(row);
                ctrl = tb;
                commit = () => { var v = tb.Text.Trim().Trim('"'); var e = Required(v); if (e == null) step.Args[f.Key] = v; return e; };
                break;
            }
            case FT.Macro:
            {
                var cb = new ComboBox();
                foreach (var m in Store.Macros.Where(m => m.Id != _edit?.Id).OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase))
                {
                    var item = new ComboBoxItem { Content = m.Name, Tag = m.Id.ToString() };
                    cb.Items.Add(item);
                    if (m.Id.ToString() == val) cb.SelectedItem = item;
                }
                if (cb.SelectedIndex < 0 && cb.Items.Count > 0) cb.SelectedIndex = 0;
                wrap.Children.Add(cb);
                if (cb.Items.Count == 0) Hint(S("Önce başka bir makro oluştur; burada seçebilirsin.", "Create another macro first, then pick it here."));
                ctrl = cb;
                commit = () =>
                {
                    if (cb.SelectedItem is not ComboBoxItem { Tag: string id }) return S("Bir makro seç", "Pick a macro");
                    step.Args[f.Key] = id;
                    return null;
                };
                break;
            }
            case FT.Point:
            {
                var (px, py) = (500, 500);
                try { (px, py) = InputSim.ParsePoint(val); } catch { }
                var x = new TextBox { Text = px.ToString(), Width = 100, Tag = "X" };
                var y = new TextBox { Text = py.ToString(), Width = 100, Tag = "Y", Margin = new Thickness(8, 0, 0, 0) };
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(x);
                row.Children.Add(y);
                var pickBtn = ScreenPickButton(S("Ekrandan seç", "Pick on screen"), async () =>
                {
                    var p = await PickPoint();
                    if (p is { } pt) { x.Text = pt.x.ToString(); y.Text = pt.y.ToString(); ShowToast(F("Konum seçildi: {0}, {1}", "Picked: {0}, {1}", pt.x, pt.y)); }
                });
                ((FrameworkElement)pickBtn).Margin = new Thickness(10, 0, 0, 0);
                row.Children.Add(pickBtn);
                wrap.Children.Add(row);
                Hint(S("İpucu: “Ekrandan seç”e bas, imleci hedefe götür ve Ctrl'ye bas.", "Tip: press “Pick on screen”, hover the target and press Ctrl."));
                ctrl = x;
                commit = () =>
                {
                    if (!int.TryParse(x.Text.Trim(), out var ix) || !int.TryParse(y.Text.Trim(), out var iy))
                        return S("Konum için X ve Y sayı olmalı", "X and Y must be numbers");
                    step.Args[f.Key] = $"{ix},{iy}";
                    return null;
                };
                break;
            }
            case FT.Time:
            {
                var tb = new TextBox { Text = val, Width = 120, Tag = "09:00", HorizontalAlignment = HorizontalAlignment.Left };
                wrap.Children.Add(tb);
                ctrl = tb;
                commit = () =>
                {
                    if (!TimeSpan.TryParse(tb.Text.Trim(), CultureInfo.InvariantCulture, out var t) || t.TotalHours >= 24)
                        return S("Saati SS:DD biçiminde yaz (ör. 09:30)", "Use HH:MM format (e.g. 09:30)");
                    step.Args[f.Key] = t.ToString(@"hh\:mm");
                    return null;
                };
                break;
            }
            case FT.Days:
            {
                var names = DayNames();
                var row = new WrapPanel();
                var chips = new List<ToggleButton>();
                for (var i = 0; i < 7; i++)
                {
                    var chip = new ToggleButton { Style = (Style)FindResource("DayChip"), Content = names[i], IsChecked = val.Contains((char)('1' + i)) };
                    chips.Add(chip);
                    row.Children.Add(chip);
                }
                wrap.Children.Add(row);
                ctrl = null;
                commit = () =>
                {
                    var v = string.Concat(chips.Select((c, i) => c.IsChecked == true ? ((char)('1' + i)).ToString() : ""));
                    if (v.Length == 0) return S("En az bir gün seç", "Pick at least one day");
                    step.Args[f.Key] = v;
                    return null;
                };
                break;
            }
            case FT.Bool:
            {
                var sw = new CheckBox { Style = (Style)FindResource("Switch"), Content = f.Label, IsChecked = val == "1" };
                wrap.Children.Add(sw);
                ctrl = sw;
                commit = () => { step.Args[f.Key] = sw.IsChecked == true ? "1" : "0"; return null; };
                break;
            }
            default: // FT.Text
            {
                var tb = new TextBox { Text = val, Tag = f.Hint ?? "" };
                wrap.Children.Add(tb);
                ctrl = tb;
                commit = () => { var v = tb.Text.Trim(); var e = Required(v); if (e == null) step.Args[f.Key] = v; return e; };
                break;
            }
        }
        if (f.Note != null) Hint(f.Note);
        return (wrap, commit, ctrl);
    }

    static string? BrowseFile(bool exeOnly)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Filter = exeOnly ? S("Programlar", "Programs") + "|*.exe"
                             : S("Programlar ve kısayollar", "Programs & shortcuts") + "|*.exe;*.lnk;*.bat;*.cmd;*.ps1;*.url|" + S("Tüm dosyalar", "All files") + "|*.*",
            DereferenceLinks = false,
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    /// <summary>Penceresi olan çalışan uygulamalar (seçim listesi için).</summary>
    static IEnumerable<string> RunningApps()
    {
        var me = Environment.ProcessId;
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { if (p.Id != me && p.MainWindowHandle != IntPtr.Zero) names.Add(p.ProcessName); }
            catch { }
            finally { p.Dispose(); }
        }
        return names;
    }
}

/// <summary>Seçicide bir grup: temel adımlar, "⌄ N daha" oku ve gelişmiş adımlar.</summary>
sealed class PickerGroup
{
    public PickerGroup(string name) { Name = name; }
    public string Name { get; }
    public TextBlock Header { get; set; } = new();
    public WrapPanel Basic { get; } = new();
    public WrapPanel More { get; } = new();
    public Button Toggle { get; } = new() { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-2, -4, 0, 10), Padding = new Thickness(10, 6, 12, 6), BorderThickness = new Thickness(0) };
    public bool Open { get; set; }

    TextBlock? _chevron, _label;
    string _closed = "", _opened = "";

    public void SetToggle(Brush accent, Style glyph, Style ghost, string closed, string opened)
    {
        _closed = closed;
        _opened = opened;
        Toggle.Style = ghost;
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        _chevron = new TextBlock { Style = glyph, Text = "", FontSize = 10, Foreground = accent, VerticalAlignment = VerticalAlignment.Center };
        _label = new TextBlock { Margin = new Thickness(8, 0, 0, 0), Foreground = accent, FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        sp.Children.Add(_chevron);
        sp.Children.Add(_label);
        Toggle.Content = sp;
        Refresh();
    }

    public void Refresh()
    {
        if (_chevron == null || _label == null) return;
        _chevron.Text = Open ? "" : "";
        _label.Text = Open ? _opened : _closed;
    }
}
