using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Triggo.Core;

namespace Triggo;

/// <summary>
/// "--snap klasör" ile açılınca: pencereyi ekran dışında açar, arayüzün farklı hallerini
/// PNG olarak kaydeder ve kapanır. Ekrana, fareye ya da diske (görüntüler hariç) dokunmaz.
/// </summary>
public partial class MainWindow
{
    public async Task RunSnapshots(string dir)
    {
        Directory.CreateDirectory(dir);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; Top = -32000;
        ShowActivated = false;
        ShowInTaskbar = false;
        Show();

        try
        {
            await Shot(dir, "01-bos.png", 1400);

            foreach (var t in Templates.All) Store.Macros.Add(t.Make());
            _animateCards = true;
            RefreshList();
            await Shot(dir, "02-liste.png", 1200);

            NavTemplates.IsChecked = true;
            await Shot(dir, "03-sablonlar.png", 1200);

            NavSettings.IsChecked = true;
            await Shot(dir, "04-ayarlar.png", 900);

            var sample = Store.Macros.First(m => m.Actions.Any(a => a.Kind == "clickText"));
            OpenEditor(sample.Clone(), false);
            await Shot(dir, "05-duzenleyici.png", 1200);

            PickAction();
            await Shot(dir, "06-secici.png", 1100);

            AfterPick(Catalog.Get("clickText")!, _ => { });
            await Task.Delay(400);
            if (FirstTextBox(DlgBody) is { } tb) tb.Text = Loc.S("Gönder", "Send");
            await Shot(dir, "07-form.png", 600);

            PickTrigger();
            await Shot(dir, "08-tetikleyici.png", 1100);

            var keys = Catalog.Get("hotkey")!;
            var chord = keys.NewStep();
            chord.Args["keys"] = "A + E";
            OpenForm(keys, chord, true, _ => { });
            await Shot(dir, "09-tuslar.png", 700);

            // Çok adımlı makro: numaralı akış, çalışan adım vurgusu, "Daha fazla ayar" açık
            CloseDialog();
            await Task.Delay(300);
            var many = Templates.All.Select(t => t.Make()).First(m => m.Actions.Count >= 3).Clone();
            many.Actions.Insert(1, new Step { Kind = "wait", Args = { ["seconds"] = "1", ["_err"] = "continue" } });
            many.WhenRunning = "restart";
            OpenEditor(many, false);
            await Task.Delay(900);
            OnStepChanged(many.Id, 1);
            await Shot(dir, "11-adimlar.png", 500);
            ((ScrollViewer)Flow.Parent).ScrollToEnd();
            await Shot(dir, "12-makro-ayrinti.png", 500);

            // Seçicide "Windows ayarları" grubunun gelişmiş seçenekleri açık
            PickAction();
            await Task.Delay(700);
            if (DlgBody.Content is StackPanel picker)
            {
                var kids = picker.Children.Cast<UIElement>().ToList();
                var head = kids.FindIndex(k => k is TextBlock tb && tb.Text == Loc.S("Windows ayarları", "Windows settings").ToUpper(Loc.Culture));
                if (head >= 0 && kids[head + 2] is Button toggle) toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(400);
                if (head >= 0) ((FrameworkElement)kids[head + 3]).BringIntoView();
            }
            await Shot(dir, "13-secici-daha.png", 700);

            // Formda ayrıntılı seçenekler (değiştirilmiş olduğu için açık gelir)
            var type = Catalog.Get("typeText")!;
            var ts = type.NewStep();
            ts.Args["text"] = Loc.S("Merhaba 👋", "Hello 👋");
            ts.Args["method"] = "paste";
            ts.Args["_delay"] = "0.5";
            OpenForm(type, ts, false, _ => { });
            await Shot(dir, "14-form-detay.png", 800);

            var setting = Catalog.Get("settingChanged")!;
            OpenForm(setting, setting.NewStep(), true, _ => { });
            await Shot(dir, "15-ayar-tetikleyici.png", 700);

            // Ayarlar: sesli komutlar açıkmış gibi (görüntü modunda mikrofona dokunulmaz)
            CloseDialog();
            LeaveEditor();
            Store.Settings.VoiceEnabled = true;
            BuildSettings();
            NavSettings.IsChecked = true;
            await Task.Delay(500);
            // Ses başlığı sayfanın üstüne gelsin
            if (SettingsHost.Children.Count > 2 && SettingsHost.Parent is FrameworkElement content && content.Parent is ScrollViewer sv)
            {
                var head = (FrameworkElement)SettingsHost.Children[2];
                sv.ScrollToVerticalOffset(head.TransformToAncestor(content).Transform(new Point(0, 0)).Y - 10);
            }
            await Shot(dir, "16-ayarlar-ses.png", 700);
            Store.Settings.VoiceEnabled = false;
            NavMacros.IsChecked = true;

            // Çevir eylemi
            var tr = Catalog.Get("translate")!;
            OpenForm(tr, tr.NewStep(), true, _ => { });
            await Shot(dir, "17-cevir.png", 700);
            CloseDialog();

            // Tıklama denetimi: "adım ekle" ve seçici düğmeleri basınca gerçekten çalışıyor mu (sınırsız adım)
            await CheckClicks(dir, many);

            // Canlı tema değişimi: yeniden başlatmadan diğer temaya geç
            CloseDialog();
            LeaveEditor();
            UI.Theme.Apply(UI.Theme.IsLight ? "dark" : "light");
            await Shot(dir, "10-canli-tema.png", 900);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(dir, "hata.txt"), ex.ToString());
        }
        Application.Current.Shutdown();
    }

    static readonly System.Reflection.MethodInfo SetIsPressed =
        typeof(System.Windows.Controls.Primitives.ButtonBase).GetMethod("SetIsPressed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

    /// <summary>Gerçek bir fare basışı gibi: basılı / bırakıldı. Basma animasyonu hata verirse tıklama hiç gerçekleşmez.</summary>
    static string? Press(System.Windows.Controls.Primitives.ButtonBase b)
    {
        try
        {
            SetIsPressed.Invoke(b, new object[] { true });
            SetIsPressed.Invoke(b, new object[] { false });
            return null;
        }
        catch (Exception ex) { return (ex.InnerException ?? ex).Message; }
    }

    static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    /// <summary>
    /// "Bir adım daha ekle"ye basıp seçiciden bir adım seçerek 40 adım ekler; her basışta animasyon hatası arar.
    /// Önce denetimin hatayı gerçekten yakaladığını sınar (eski hata: kaydırma animasyonu düğmenin ölçeğini siliyordu).
    /// </summary>
    async Task CheckClicks(string dir, Macro sample)
    {
        var report = new List<string>();
        var control = new Button { Style = (Style)FindResource("AddSlot"), RenderTransform = new TranslateTransform() };
        Flow.Children.Add(control);
        var caught = Press(control) != null;
        Flow.Children.Remove(control);
        report.Add("denetim eski hatayı yakalıyor: " + (caught ? "evet" : "HAYIR"));

        var m = sample.Clone();
        OpenEditor(m, false);
        await Task.Delay(600);
        var def = Catalog.Get("wait")!; // temel bir adım: seçilince formu açılır, "Tamam"a basılır
        var start = m.Actions.Count;
        var errors = new List<string>();
        for (var i = 0; i < 40; i++)
        {
            RenderFlow(true); // her seferinde ekrana girme animasyonuyla
            var add = Flow.Children.OfType<Button>().Last(b => b.Style == (Style)FindResource("AddSlot"));
            if (Press(add) is { } e1) errors.Add($"{i}: adım ekle: {e1}");
            foreach (var b in Descendants<System.Windows.Controls.Primitives.ButtonBase>(Flow).Where(b => b.IsVisible))
                if (Press(b) is { } e2) { errors.Add($"{i}: akış düğmesi: {e2}"); break; }
            add.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(30);
            var tile = Descendants<Button>(DlgBody).FirstOrDefault(b => Descendants<TextBlock>(b).Any(t => t.Text == def.Title));
            if (tile == null) { errors.Add($"{i}: seçicide “{def.Title}” yok"); break; }
            if (Press(tile) is { } e3) errors.Add($"{i}: seçici kutusu: {e3}");
            tile.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            await Task.Delay(30);
            if (Overlay.Visibility == Visibility.Visible)
            {
                if (Press(DlgOk) is { } e4) errors.Add($"{i}: Tamam: {e4}");
                DlgOk.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                await Task.Delay(10);
            }
        }
        report.Add($"eklenen adım: {m.Actions.Count - start} / 40 (toplam {m.Actions.Count})");
        report.Add($"akıştaki numaralı satır: {Flow.Children.Count}");
        report.AddRange(errors.Take(10).Select(e => "HATA " + e));
        File.WriteAllLines(Path.Combine(dir, "kontrol.txt"), report);
        if (!caught || errors.Count > 0 || m.Actions.Count - start != 40)
            throw new InvalidOperationException("Tıklama denetimi başarısız:\n" + string.Join("\n", report));
    }

    static System.Windows.Controls.TextBox? FirstTextBox(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is System.Windows.Controls.TextBox t) return t;
            if (FirstTextBox(child) is { } found) return found;
        }
        return null;
    }

    async Task Shot(string dir, string name, int waitMs)
    {
        await Task.Delay(waitMs);
        var root = (FrameworkElement)Content;
        var dpi = VisualTreeHelper.GetDpi(this);
        var w = root.ActualWidth;
        var h = root.ActualHeight;
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
        var rtb = new RenderTargetBitmap((int)(w * dpi.DpiScaleX), (int)(h * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        rtb.Render(bg);
        rtb.Render(root);
        // Sağdan sola dillerde gerçek pencereyi Windows yansıtır; ekran dışı çekimde bunu biz yaparız
        BitmapSource img = FlowDirection == FlowDirection.RightToLeft ? new TransformedBitmap(rtb, new ScaleTransform(-1, 1)) : rtb;
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(img));
        using var fs = File.Create(Path.Combine(dir, name));
        enc.Save(fs);
    }
}
