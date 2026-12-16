using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Triggo.Core;
using Triggo.Native;
using Triggo.UI;
using static Triggo.Core.Loc;

namespace Triggo;

public partial class MainWindow : Window
{
    FrameworkElement _page;
    bool _animateCards = true;
    bool _hideHintShown;
    readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.6) };

    public MainWindow()
    {
        InitializeComponent();
        _page = MacrosPage;
        if (Loc.Rtl) FlowDirection = FlowDirection.RightToLeft; // Arapça, Farsça, İbranice, Urduca…
        HookVoiceEvents();
        IsVisibleChanged += (_, _) => UpdateVoiceMonitor();

        SourceInitialized += (_, _) => StyleWindowFrame();
        StateChanged += (_, _) =>
        {
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            UpdateVoiceMonitor();
            MaxBtn.Content = WindowState == WindowState.Maximized ? "" : "";
        };
        SizeChanged += (_, _) => Dialog.MaxHeight = Math.Max(300, ActualHeight - 80);

        Store.Changed += () => Dispatcher.BeginInvoke(RefreshList);
        Engine.RunningChanged += (id, running) => Dispatcher.BeginInvoke(() =>
        {
            foreach (var vm in MacroList.Items.OfType<MacroVM>().Where(v => v.M.Id == id)) vm.IsRunning = running;
            if (!running) ClearLiveStep(id);
        });
        Engine.StepChanged += (id, index) => Dispatcher.BeginInvoke(() => OnStepChanged(id, index));
        App.Triggers.ConflictsChanged += () => Dispatcher.BeginInvoke(() =>
        {
            foreach (var vm in MacroList.Items.OfType<MacroVM>()) vm.Conflict = App.Triggers.Conflicts.Contains(vm.M.Id);
            UpdateStatus();
        });
        App.PausedChanged += UpdateStatus;
        _toastTimer.Tick += (_, _) => HideToast();

        RefreshList();
        BuildTemplates();
        BuildSettings();
        UpdateStatus();
        Theme.Changed += OnThemeChanged;

        // Ortam animasyonları
        Anim.Float(Blob1, TranslateTransform.XProperty, 0, -160, 9);
        Anim.Float(Blob1, TranslateTransform.YProperty, 0, 60, 7);
        Anim.Float(Blob2, TranslateTransform.XProperty, 0, 140, 11);
        Anim.Float(FloatY, TranslateTransform.YProperty, 0, -9, 1.8);
        Anim.Float(RingScale, ScaleTransform.ScaleXProperty, 1, 2.4, 1.1);
        Anim.Float(RingScale, ScaleTransform.ScaleYProperty, 1, 2.4, 1.1);
        Anim.Float(StatusRing, OpacityProperty, 0.5, 0, 1.1);

        Loaded += (_, _) => Anim.In(MacrosPage, 18);
    }

    /// <summary>Windows 11: yuvarlak köşeler + koyu, ince pencere kenarı.</summary>
    void StyleWindowFrame()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        // Kenar rengi COLORREF (0x00BBGGRR) olarak
        int round = 2, dark = Theme.IsLight ? 0 : 1, border = Theme.IsLight ? 0x00DED9D3 : 0x003A2B26;
        Win32.DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));
        Win32.DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        Win32.DwmSetWindowAttribute(hwnd, 34, ref border, sizeof(int));
    }

    /// <summary>XAML renkleri kendiliğinden değişir; koddan çizilen parçaları yeniden çiz.</summary>
    void OnThemeChanged()
    {
        if (Overlay.Visibility == Visibility.Visible) CloseDialog();
        StyleWindowFrame();
        TemplateList.Items.Clear();
        BuildTemplates();
        BuildSettings();
        if (_edit != null) RenderFlow();
        RefreshList();
        UpdateStatus();
    }

    // ---------------- Pencere düğmeleri ----------------

    void Min_Click(object s, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    void Max_Click(object s, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    void Close_Click(object s, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        // Kapatınca arka planda çalışmaya devam et (tepsiden çıkılır)
        e.Cancel = true;
        if (EditorPage.Visibility == Visibility.Visible) SaveEditor(false);
        Hide();
        if (!_hideHintShown && !Store.Settings.Welcomed)
        {
            _hideHintShown = true;
            Store.Settings.Welcomed = true;
            Store.SaveSettings();
            App.Notify("Triggo", S("Arka planda çalışmaya devam ediyorum. Simgeme tıklayarak beni açabilirsin.",
                                  "Still running in the background. Click my tray icon to open me."));
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Overlay.Visibility == Visibility.Visible && Keyboard.FocusedElement is not HotkeyBox)
        {
            CloseDialog();
            e.Handled = true;
        }
        base.OnPreviewKeyDown(e);
    }

    // ---------------- Sayfalar ----------------

    void ShowPage(FrameworkElement page, bool sideways = false)
    {
        if (_page == page) return;
        foreach (var p in new FrameworkElement[] { MacrosPage, TemplatesPage, SettingsPage, EditorPage })
            p.Visibility = p == page ? Visibility.Visible : Visibility.Collapsed;
        _page = page;
        UpdateVoiceMonitor();
        if (sideways) Anim.In(page, 0, 40, 340);
        else Anim.In(page, 18);
    }

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded || _suppressNav) return;
        if (EditorPage.Visibility == Visibility.Visible) { SaveEditor(false); _edit = null; }
        if (sender == NavMacros) { _animateCards = true; RefreshList(); ShowPage(MacrosPage); }
        else if (sender == NavTemplates) { ShowPage(TemplatesPage); AnimateChildren(TemplateList); }
        else if (sender == NavSettings) ShowPage(SettingsPage);
    }

    void GoTemplates_Click(object s, RoutedEventArgs e) => NavTemplates.IsChecked = true;

    void AnimateChildren(ItemsControl list)
    {
        for (var i = 0; i < list.Items.Count; i++)
            if (list.Items[i] is UIElement el) Anim.In(el, 16, 0, 320, i * 40);
    }

    // ---------------- Makro listesi ----------------

    void RefreshList()
    {
        var q = SearchBox.Text.Trim();
        var vms = Store.Macros
            .Where(m => q.Length == 0 || m.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                        || (m.Trigger != null && Catalog.Summarize(m.Trigger).Contains(q, StringComparison.CurrentCultureIgnoreCase)))
            .Select((m, i) => new MacroVM(m, i)
            {
                Conflict = App.Triggers.Conflicts.Contains(m.Id),
                IsRunning = Engine.IsRunning(m.Id),
            })
            .ToList();
        MacroList.ItemsSource = vms;

        var total = Store.Macros.Count;
        var active = Store.Macros.Count(m => m.Enabled && m.IsComplete);
        MacrosSub.Text = total == 0 ? S("Başlamak için yeni bir makro oluştur.", "Create a new macro to get started.")
            : F("{0} makro · {1} tanesi aktif", "{0} macros · {1} active", total, active);
        EmptyState.Visibility = total == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (total == 0 && _page == MacrosPage) Anim.In(EmptyState, 20);
        UpdateStatus();
        Dispatcher.BeginInvoke(() => _animateCards = false, DispatcherPriority.ContextIdle);
    }

    void Search_Changed(object s, TextChangedEventArgs e) { if (IsLoaded) RefreshList(); }

    void Card_Loaded(object sender, RoutedEventArgs e)
    {
        if (!_animateCards) return;
        var el = (FrameworkElement)sender;
        if (el.DataContext is MacroVM vm) Anim.In(el, 16, 0, 320, Math.Min(vm.Index, 12) * 40);
    }

    void Card_Click(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is MacroVM vm) OpenEditor(vm.M.Clone(), false);
    }

    void Run_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not MacroVM vm) return;
        if (Engine.IsRunning(vm.M.Id))
        {
            Engine.Stop(vm.M.Id);
            ShowToast(F("“{0}” durduruldu", "“{0}” stopped", vm.Name));
            return;
        }
        RunFromUi(vm.M);
    }

    /// <summary>Uygulamadan çalıştırma: pencereyi küçült ki eylemler hedef uygulamaya gitsin.</summary>
    void RunFromUi(Macro m)
    {
        if (!m.IsComplete) { ShowToast(S("Önce bir tetikleyici ve en az bir eylem ekle.", "Add a trigger and at least one action first."), true); return; }
        WindowState = WindowState.Minimized;
        Engine.Fire(m, new FireContext { Manual = true, Test = true });
    }

    void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not MacroVM vm) return;
        vm.M.Enabled = ((CheckBox)sender).IsChecked == true;
        Store.SaveMacros();
        ShowToast(vm.M.Enabled ? F("“{0}” açıldı", "“{0}” enabled", vm.Name) : F("“{0}” kapatıldı", "“{0}” disabled", vm.Name));
    }

    void NewMacro_Click(object s, RoutedEventArgs e) => OpenEditor(new Macro(), true);

    // ---------------- Durum ----------------

    void UpdateStatus()
    {
        var paused = Store.Settings.PauseAll;
        var active = Store.Macros.Count(m => m.Enabled && m.IsComplete);
        ActiveSwitch.IsChecked = !paused;
        var color = (Brush)FindResource(paused ? "FaintBrush" : "ActionBrush");
        StatusDot.Fill = color;
        StatusRing.Fill = color;
        StatusRing.Visibility = paused ? Visibility.Hidden : Visibility.Visible;
        StatusTitle.Text = paused ? S("Duraklatıldı", "Paused") : S("Çalışıyor", "Running");
        StatusSub.Text = paused ? S("Hiçbir makro tetiklenmez", "No macro will trigger")
            : F("{0} makro açık", "{0} macros armed", active);
    }

    void ActiveSwitch_Click(object s, RoutedEventArgs e)
    {
        App.SetPaused(ActiveSwitch.IsChecked != true);
        ShowToast(Store.Settings.PauseAll ? S("Tüm makrolar duraklatıldı", "All macros paused") : S("Makrolar yeniden aktif", "Macros active again"));
    }

    // ---------------- Bildirim balonu ----------------

    public void ShowToast(string text, bool error = false)
    {
        ToastText.Text = text;
        ToastIcon.Text = error ? "" : "";
        ToastIcon.Foreground = (Brush)FindResource(error ? "DangerBrush" : "ActionBrush");
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ToastY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(20, 0, TimeSpan.FromMilliseconds(320)) { EasingFunction = ease });
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200)));
        _toastTimer.Stop();
        _toastTimer.Start();
        if (error) Anim.Shake(Toast);
    }

    void HideToast()
    {
        _toastTimer.Stop();
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(250)));
        ToastY.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, TimeSpan.FromMilliseconds(250)));
    }
}
