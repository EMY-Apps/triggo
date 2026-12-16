using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Triggo.Core;
using Triggo.UI;
using static Triggo.Core.Loc;

namespace Triggo;

/// <summary>Şablonlar ve Ayarlar sayfaları.</summary>
public partial class MainWindow
{
    public const string RepoUrl = "https://github.com/emy-apps/makro";

    static string Version => Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";

    // ---------------- Şablonlar ----------------

    void BuildTemplates()
    {
        foreach (var t in Templates.All)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new Border
            {
                Width = 46, Height = 46, CornerRadius = new CornerRadius(13), Background = Res("AccentGradient"), VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Style = (Style)FindResource("Glyph"), Text = t.Icon, FontSize = 18, Foreground = Brushes.White },
            });
            var text = new StackPanel { Margin = new Thickness(14, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = t.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            text.Children.Add(new TextBlock { Text = t.Desc, FontSize = 12.5, Foreground = Res("SubBrush"), Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap });
            Grid.SetColumn(text, 1);
            g.Children.Add(text);
            var arrow = new TextBlock { Style = (Style)FindResource("Glyph"), Text = "", FontSize = 11, Foreground = Res("FaintBrush") };
            Grid.SetColumn(arrow, 2);
            g.Children.Add(arrow);

            var b = new Button { Style = (Style)FindResource("Tile"), Content = g, Width = 340, MinHeight = 92, Margin = new Thickness(0, 0, 14, 14), Padding = new Thickness(16) };
            var tpl = t;
            b.Click += (_, _) => OpenEditor(tpl.Make(), true, fromTemplate: true);
            TemplateList.Items.Add(b);
        }
    }

    // ---------------- Ayarlar ----------------

    void BuildSettings()
    {
        var st = Store.Settings;
        SettingsHost.Children.Clear();

        SettingsHost.Children.Add(Section(S("GENEL", "GENERAL")));
        SettingsHost.Children.Add(Card(
            Row(S("Windows ile başlat", "Start with Windows"), S("Bilgisayar açılınca Triggo arka planda sessizce başlasın.", "Start Triggo quietly in the background when you sign in."),
                Switch(st.StartWithWindows, v => { st.StartWithWindows = v; Store.SaveSettings(); Store.ApplyStartup(); })),
            Row(S("Bildirimler", "Notifications"), S("Bir makro hata verirse köşede kısa bir mesaj göster.", "Show a short message when a macro fails."),
                Switch(st.ShowNotifications, v => { st.ShowNotifications = v; Store.SaveSettings(); })),
            Row(S("Tema", "Theme"), S("Açık, koyu ya da Windows'un temasını takip etsin.", "Light, dark, or follow Windows."),
                Choice(new[] { ("system", S("Sistem", "System")), ("light", S("Açık", "Light")), ("dark", S("Koyu", "Dark")) }, st.Theme, v =>
                {
                    if (v == st.Theme) return;
                    st.Theme = v;
                    Store.SaveSettings();
                    // Ayarlar sayfası da yeniden çizileceği için seçim olayı bitince uygula
                    Dispatcher.BeginInvoke(() => Theme.Apply(v));
                })),
            Row(S("Dil", "Language"), F("{0} dil. Değişiklik uygulama yeniden başlayınca geçerli olur.", "{0} languages. Applies after restarting the app.", Languages.All.Length),
                LanguageChoice(st.Language, v =>
                {
                    if (v == st.Language) return;
                    st.Language = v;
                    Store.SaveSettings();
                    Confirm(S("Yeniden başlatılsın mı?", "Restart now?"), S("Dil değişikliği için Triggo yeniden başlatılacak.", "Triggo will restart to apply the language."),
                        S("Yeniden başlat", "Restart"), Restart);
                })),
            Row(S("Yazma hızı", "Typing speed"), S("Bir uygulama hızlı yazılan metni kaçırıyorsa yavaşlat.", "Slow down if an app misses fast typed text."),
                Choice(new[] { ("0", S("Anında", "Instant")), ("4", S("Hızlı", "Fast")), ("15", S("Normal", "Normal")), ("40", S("Yavaş", "Slow")) },
                    st.TypingDelayMs.ToString(), v => { st.TypingDelayMs = int.Parse(v); Store.SaveSettings(); }))
        ));

        SettingsHost.Children.Add(Section(S("SESLİ KOMUTLAR", "VOICE COMMANDS")));
        SettingsHost.Children.Add(VoiceCard());

        SettingsHost.Children.Add(Section(S("VERİLER", "DATA")));
        SettingsHost.Children.Add(Card(
            Row(S("Dışa aktar", "Export"), S("Makrolarını bir .macro dosyasına kaydet. Güvenlik için şifreler dahil edilmez.", "Save your macros to a .macro file. Passwords are not included."),
                ActionBtn(S("Dışa aktar", "Export"), ExportMacros)),
            Row(S("İçe aktar", "Import"), S("Bir .macro dosyasından makro ekle (mevcutlar silinmez).", "Add macros from a .macro file (existing ones stay)."),
                ActionBtn(S("İçe aktar", "Import"), ImportMacros)),
            Row(S("Veri klasörü", "Data folder"), Store.Dir,
                ActionBtn(S("Klasörü aç", "Open folder"), () => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{Store.Dir}\"") { UseShellExecute = true })))
        ));

        SettingsHost.Children.Add(Section(S("HAKKINDA", "ABOUT")));
        var about = new Grid { Margin = new Thickness(18, 16, 18, 16) };
        about.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        about.ColumnDefinitions.Add(new ColumnDefinition());
        about.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        about.Children.Add(new Image { Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/logo.png")), Width = 48, Height = 48 });
        var info = new StackPanel { Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        info.Children.Add(new TextBlock { Text = $"Triggo {Version}", FontSize = 16, FontWeight = FontWeights.SemiBold });
        info.Children.Add(new TextBlock { Text = S("Kaynak kodu açık · Tüm hakları saklıdır · Reklamsız, izlemesiz", "Source available · All rights reserved · No ads, no tracking"), FontSize = 12.5, Foreground = Res("SubBrush"), Margin = new Thickness(0, 3, 0, 0) });
        Grid.SetColumn(info, 1);
        about.Children.Add(info);
        var links = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        links.Children.Add(ActionBtn(S("Kayıtlar", "Logs"), () => { if (File.Exists(Store.LogFile)) Process.Start(new ProcessStartInfo(Store.LogFile) { UseShellExecute = true }); else ShowToast(S("Henüz kayıt yok", "No logs yet")); }));
        var gh = ActionBtn("GitHub", () => Process.Start(new ProcessStartInfo(RepoUrl) { UseShellExecute = true }));
        gh.Margin = new Thickness(8, 0, 0, 0);
        links.Children.Add(gh);
        Grid.SetColumn(links, 2);
        about.Children.Add(links);
        SettingsHost.Children.Add(Card(about));
        UpdateVoiceMonitor();
    }

    void Restart()
    {
        if (Environment.ProcessPath is { } exe) Process.Start(new ProcessStartInfo(exe, "--restart") { UseShellExecute = true });
        App.ExitApp();
    }

    void ExportMacros()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            FileName = S("makrolarim", "my-macros") + ".macro", DefaultExt = ".macro", AddExtension = true,
            Filter = S("Triggo dosyası", "Triggo file") + " (*.macro)|*.macro",
        };
        if (dlg.ShowDialog() != true) return;
        Store.Export(dlg.FileName);
        ShowToast(S("Dışa aktarıldı (şifreler hariç)", "Exported (without passwords)"));
    }

    void ImportMacros()
    {
        // Eski yedekler .json idi: ikisi de açılır
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = S("Triggo dosyası", "Triggo file") + " (*.macro)|*.macro;*.json" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var n = Store.Import(dlg.FileName);
            ShowToast(F("{0} makro eklendi", "{0} macros imported", n));
        }
        catch (Exception ex) { ShowToast(S("Dosya okunamadı: ", "Could not read file: ") + ex.Message, true); }
    }

    // ---------------- Küçük yapı taşları ----------------

    UIElement Section(string text) => new TextBlock
    {
        Text = text, FontSize = 11.5, FontWeight = FontWeights.Bold, Foreground = Res("FaintBrush"), Margin = new Thickness(4, 6, 0, 10),
    };

    UIElement Card(params UIElement[] rows)
    {
        var sp = new StackPanel();
        for (var i = 0; i < rows.Length; i++)
        {
            if (i > 0) sp.Children.Add(new Border { Height = 1, Background = Res("BorderBrush"), Margin = new Thickness(18, 0, 18, 0) });
            sp.Children.Add(rows[i]);
        }
        return new Border
        {
            CornerRadius = new CornerRadius(16), Background = Res("SurfaceBrush"), BorderBrush = Res("BorderBrush"), BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 24), Child = sp,
        };
    }

    UIElement Row(string title, string desc, FrameworkElement control)
    {
        var g = new Grid { Margin = new Thickness(18, 14, 18, 14) };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var t = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
        t.Children.Add(new TextBlock { Text = title, FontSize = 14.5, FontWeight = FontWeights.SemiBold });
        t.Children.Add(new TextBlock { Text = desc, FontSize = 12.5, Foreground = Res("SubBrush"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
        g.Children.Add(t);
        control.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(control, 1);
        g.Children.Add(control);
        return g;
    }

    FrameworkElement Switch(bool value, Action<bool> changed)
    {
        var cb = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = value };
        cb.Click += (_, _) => changed(cb.IsChecked == true);
        return cb;
    }

    FrameworkElement Choice((string value, string label)[] options, string current, Action<string> changed)
    {
        var cb = new ComboBox { Width = 170 };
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

    /// <summary>Dil seçici: her dil kendi adıyla; çevirisi tamamlanmamış olanlarda oran yazar.</summary>
    FrameworkElement LanguageChoice(string current, Action<string> changed)
    {
        var embedded = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceNames().ToHashSet();
        var cb = new ComboBox { Width = 220, MaxDropDownHeight = 420 };
        foreach (var l in Languages.All)
        {
            var has = l.Code is "tr" or "en" || embedded.Contains($"lang.{l.Code}.json");
            var cov = has ? Loc.Coverage(l.Code) : 0;
            var label = l.Native + (l.Native != l.English ? $"  ·  {l.English}" : "") + (cov is > 0 and < 0.95 ? $"  ({cov:P0})" : "");
            var item = new ComboBoxItem { Content = label, Tag = l.Code, FlowDirection = FlowDirection.LeftToRight };
            cb.Items.Add(item);
            if (string.Equals(l.Code, current, StringComparison.OrdinalIgnoreCase)) cb.SelectedItem = item;
        }
        if (cb.SelectedIndex < 0) cb.SelectedIndex = 0;
        cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem i) changed((string)i.Tag); };
        return cb;
    }

    Button ActionBtn(string text, Action click)
    {
        var b = new Button { Style = (Style)FindResource("Ghost"), Content = text, Padding = new Thickness(14, 8, 14, 8) };
        b.Click += (_, _) => click();
        return b;
    }
}
