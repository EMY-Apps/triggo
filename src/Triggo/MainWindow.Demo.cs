using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Triggo.Core;
using static Triggo.Core.Loc;

namespace Triggo;

/// <summary>
/// Tanıtım kaydı (README'deki GIF'ler): <c>Triggo.exe --demo klasör [--en] [--light]</c>.
/// Pencere ekran dışında açılır, senaryolar sahte bir fare imleciyle oynatılır ve her kare PNG olarak yazılır
/// (klasör/senaryo/f0000.bmp + kareler.txt). Hiçbir eylem gerçekten çalışmaz, hiçbir şey kaydedilmez.
/// GIF'e çevirmek: tools/make-demo.ps1.
/// </summary>
public partial class MainWindow
{
    Canvas? _demoLayer;
    System.Windows.Shapes.Path? _cursor;
    Ellipse? _ripple;
    DispatcherTimer? _recTimer;
    string _recDir = "";
    readonly List<(string file, double ms)> _recFrames = new();
    Stopwatch _recClock = new();

    /// <summary>Kare çekmek yavaş olduğu için senaryo ağır çekimde oynatılır, GIF bu kadar hızlandırılır (tools/make-demo.ps1).</summary>
    public const double Slow = 2.5;

    static Task Wait(double ms) => Task.Delay((int)(ms * Slow));

    public async Task RunDemos(string dir)
    {
        Directory.CreateDirectory(dir);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000; Top = -32000;
        ShowActivated = false;
        ShowInTaskbar = false;
        Show();
        try
        {
            foreach (var t in Templates.All.Take(6)) Store.Macros.Add(t.Make());
            _animateCards = true;
            RefreshList();
            await Wait(1500);
            AddDemoLayer();

            await Record(dir, "olustur", DemoCreate);
            await Record(dir, "adimlar", DemoSteps);
            await Record(dir, "cevir", DemoTranslate);
        }
        catch (Exception ex)
        {
            File.WriteAllText(System.IO.Path.Combine(dir, "hata.txt"), ex.ToString());
        }
        Application.Current.Shutdown();
    }

    // ---------------- Kayıt ----------------

    async Task Record(string dir, string name, Func<Task> scenario)
    {
        _recDir = System.IO.Path.Combine(dir, name);
        if (Directory.Exists(_recDir)) Directory.Delete(_recDir, true);
        Directory.CreateDirectory(_recDir);
        _recFrames.Clear();
        _recClock = Stopwatch.StartNew();
        _recTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        _recTimer.Tick += (_, _) => Capture();
        _recTimer.Start();
        Capture();
        await scenario();
        await Wait(400);
        Capture();
        _recTimer.Stop();

        // ffmpeg concat listesi: her karenin ekranda kalma süresi; son kare biraz beklesin
        var lines = new List<string>();
        for (var i = 0; i < _recFrames.Count; i++)
        {
            var dur = i + 1 < _recFrames.Count ? (_recFrames[i + 1].ms - _recFrames[i].ms) / 1000 : 2.5;
            lines.Add($"file '{_recFrames[i].file}'");
            lines.Add("duration " + Math.Max(0.02, dur).ToString("0.000", CultureInfo.InvariantCulture));
        }
        lines.Add($"file '{_recFrames[^1].file}'");
        File.WriteAllLines(System.IO.Path.Combine(_recDir, "kareler.txt"), lines);
    }

    void Capture()
    {
        var root = (FrameworkElement)Content;
        // Hızlı olsun diye 96 DPI ve sıkıştırmasız BMP: kare çekmek ne kadar kısa sürerse animasyon o kadar akıcı kaydedilir
        var w = root.ActualWidth;
        var h = root.ActualHeight;
        var bg = new DrawingVisual();
        using (var dc = bg.RenderOpen()) dc.DrawRectangle(Background, null, new Rect(0, 0, w, h));
        var rtb = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(bg);
        rtb.Render(root);
        var file = $"f{_recFrames.Count:0000}.bmp";
        var enc = new BmpBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using (var fs = File.Create(System.IO.Path.Combine(_recDir, file))) enc.Save(fs);
        _recFrames.Add((file, _recClock.Elapsed.TotalMilliseconds));
    }

    // ---------------- Sahte imleç ----------------

    void AddDemoLayer()
    {
        _demoLayer = new Canvas { IsHitTestVisible = false };
        Panel.SetZIndex(_demoLayer, 1000);
        Grid.SetRowSpan(_demoLayer, 10);
        Grid.SetColumnSpan(_demoLayer, 10);
        _ripple = new Ellipse
        {
            Width = 34, Height = 34, StrokeThickness = 3, Opacity = 0,
            Stroke = (Brush)FindResource("ActionBrush"), Fill = new SolidColorBrush(Color.FromArgb(40, 120, 110, 255)),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new ScaleTransform(0.4, 0.4),
        };
        _cursor = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M0,0 L0,18 L4.6,13.6 L7.8,20.6 L10.6,19.4 L7.5,12.6 L13.5,12.6 Z"),
            Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 1.5, Opacity = 0.35 },
        };
        _demoLayer.Children.Add(_ripple);
        _demoLayer.Children.Add(_cursor);
        Canvas.SetLeft(_cursor, 760);
        Canvas.SetTop(_cursor, 420);
        Root.Children.Add(_demoLayer);
    }

    async Task MoveTo(FrameworkElement el, double fx = 0.5, double fy = 0.5)
    {
        el.BringIntoView();
        await Wait(120);
        var p = el.TranslatePoint(new Point(el.ActualWidth * fx, el.ActualHeight * fy), Root);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var d = new Duration(TimeSpan.FromMilliseconds(520 * Slow));
        _cursor!.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(p.X, d) { EasingFunction = ease });
        _cursor.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(p.Y, d) { EasingFunction = ease });
        await Wait(600);
    }

    async Task ClickOn(FrameworkElement el, Action? act = null, double fx = 0.5, double fy = 0.5)
    {
        await MoveTo(el, fx, fy);
        var p = new Point(Canvas.GetLeft(_cursor), Canvas.GetTop(_cursor));
        Canvas.SetLeft(_ripple, p.X - 17);
        Canvas.SetTop(_ripple, p.Y - 17);
        var d = new Duration(TimeSpan.FromMilliseconds(420 * Slow));
        var st = (ScaleTransform)_ripple!.RenderTransform;
        st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.4, 1.3, d));
        st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.4, 1.3, d));
        _ripple.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, d));
        await Wait(180);
        if (act != null) act();
        else if (el is ButtonBase b) b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await Wait(500);
    }

    static async Task TypeInto(TextBox tb, string text, int msPerChar = 75)
    {
        tb.Focus();
        foreach (var c in text)
        {
            tb.Text += c;
            tb.CaretIndex = tb.Text.Length;
            await Wait(msPerChar);
        }
        await Wait(300);
    }

    static T? Find<T>(DependencyObject root, Func<T, bool> ok) where T : DependencyObject =>
        Descendants<T>(root).FirstOrDefault(ok);

    static Button? ButtonWithText(DependencyObject root, string text) =>
        Find<Button>(root, b => b.IsVisible && (Equals(b.Content, text) || Descendants<TextBlock>(b).Any(t => t.Text == text)));

    Button Tile(string kind)
    {
        var title = Catalog.Get(kind)!.Title;
        return Find<Button>(DlgBody, b => b.Style == (Style)FindResource("Tile") && Descendants<TextBlock>(b).Any(t => t.Text == title))
               ?? throw new InvalidOperationException("Seçicide yok: " + kind);
    }

    /// <summary>Gösterim için kaydet: gerçek kaydetme tetikleyicileri (kısayol tuşlarını) kurardı, burada sadece listeye ekler.</summary>
    async Task DemoSave()
    {
        var save = ButtonWithText(EditorPage, S("Kaydet", "Save"))!;
        await ClickOn(save, () =>
        {
            _edit!.Name = NameBox.Text.Trim().Length > 0 ? NameBox.Text.Trim() : AutoName(_edit);
            Store.Macros.Insert(0, _edit.Clone());
            ShowToast(S("Kaydedildi", "Saved"));
            LeaveEditor();
        });
        await Wait(1400);
    }

    // ---------------- Senaryolar ----------------

    /// <summary>Yeni makro: Ctrl + Alt + P'ye basınca yazı yazsın.</summary>
    async Task DemoCreate()
    {
        NavMacros.IsChecked = true;
        await Wait(500);
        await ClickOn(ButtonWithText(MacrosPage, S("Yeni makro", "New macro"))!);
        await Wait(500);
        if (Overlay.Visibility != Visibility.Visible) PickTrigger();
        await Wait(700);

        await ClickOn(Tile("hotkey"));
        await Wait(500);
        var hb = Find<UI.HotkeyBox>(DlgBody, _ => true)!;
        await ClickOn(hb, () => hb.Focus());
        foreach (var k in new[] { "Ctrl", "Ctrl + Alt", "Ctrl + Alt + P" }) { hb.Text = k; await Wait(350); }
        await Wait(400);
        await ClickOn(DlgOk);
        await Wait(700);

        var add = Flow.Children.OfType<Button>().Last(b => b.Style == (Style)FindResource("AddSlot"));
        await ClickOn(add);
        await Wait(700);
        await ClickOn(Tile("typeText"));
        await Wait(500);
        var tb = Find<TextBox>(DlgBody, t => t is not UI.HotkeyBox && t.IsVisible)!;
        await ClickOn(tb, () => tb.Focus(), 0.2, 0.5);
        await TypeInto(tb, S("Merhaba! Nasılsın? 👋", "Hi there! How are you? 👋"), 60);
        await ClickOn(DlgOk);
        await Wait(800);

        await ClickOn(NameBox, () => NameBox.Focus(), 0.15, 0.5);
        NameBox.Text = "";
        await TypeInto(NameBox, S("Selam yaz", "Type a greeting"), 70);
        await DemoSave();
    }

    /// <summary>Araya adım ekle, sonra adımların sırayla çalışmasını göster.</summary>
    async Task DemoSteps()
    {
        var m = Templates.All.Select(t => t.Make()).First(x => x.Actions.Count >= 3).Clone();
        OpenEditor(m, false);
        await Wait(1200);

        // 1. ve 2. adımın arasındaki "+" (fare üstüne gelince görünür)
        var gaps = Descendants<Button>(Flow).Where(b => b.Style == (Style)FindResource("IconBtn") && Equals(b.Content, "")).ToList();
        var gap = gaps.Count > 1 ? gaps[1] : gaps.FirstOrDefault();
        if (gap != null)
        {
            await MoveTo(gap);
            gap.Opacity = 1;
            await Wait(300);
            await ClickOn(gap);
            await Wait(700);
            var wait = Tile("wait");
            await ClickOn(wait);
            await Wait(500);
            var sec = Find<TextBox>(DlgBody, t => t.IsVisible)!;
            await ClickOn(sec, () => sec.Focus(), 0.2, 0.5);
            sec.Text = "";
            await TypeInto(sec, "2", 100);
            await ClickOn(DlgOk);
            await Wait(900);
        }

        // "Dene": adımlar sırayla vurgulanır (gerçekten çalıştırılmaz)
        var test = ButtonWithText(EditorPage, S("Dene", "Test"))!;
        await ClickOn(test, () => { });
        for (var i = 0; i < _edit!.Actions.Count; i++)
        {
            OnStepChanged(_edit.Id, i);
            await Wait(800);
        }
        ClearLiveStep(_edit.Id);
        ShowToast(S("Bitti ✓", "Done ✓"));
        await Wait(1500);
        LeaveEditor();
        await Wait(600);
    }

    /// <summary>Seçicide arama + Çevir adımı.</summary>
    async Task DemoTranslate()
    {
        var m = new Macro { Name = S("Seçili metni çevir", "Translate selection"), Trigger = Catalog.Get("hotkey")!.NewStep() };
        m.Trigger.Args["keys"] = "Ctrl + Alt + T";
        OpenEditor(m, false);
        await Wait(1100);

        var add = Flow.Children.OfType<Button>().Last(b => b.Style == (Style)FindResource("AddSlot"));
        await ClickOn(add);
        await Wait(700);
        var search = Find<TextBox>(DlgBody, t => t.IsVisible)!;
        await ClickOn(search, () => search.Focus(), 0.25, 0.5);
        await TypeInto(search, S("çevir", "transl"), 110);
        await Wait(500);
        await ClickOn(Tile("translate"));
        await Wait(600);

        var lang = Find<ComboBox>(DlgBody, c => c.IsVisible)!;
        await ClickOn(lang, () =>
        {
            var item = lang.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, "de"));
            if (item != null) lang.SelectedItem = item;
        });
        await Wait(600);
        await ClickOn(DlgOk);
        await Wait(900);
        await DemoSave();
    }
}
