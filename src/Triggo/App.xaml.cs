using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Windows;
using Triggo.Core;
using WF = System.Windows.Forms;

namespace Triggo;

public partial class App : Application
{
    public static TriggerHost Triggers { get; private set; } = null!;
    static WF.NotifyIcon? _tray;
    static Mutex? _mutex;
    static EventWaitHandle? _showSignal;
    MainWindow? _window;

    protected override void OnStartup(StartupEventArgs e)
    {
        // Görüntü alma modu hiçbir şey kurmadığı ve yazmadığı için çalışan kopyayla yan yana açılabilir
        // --demo: README'deki tanıtım GIF'leri için kare kaydı (görüntü alma moduyla aynı kurallar)
        var demo = e.Args.Contains("--demo");
        var snapIdx = Array.IndexOf(e.Args, demo ? "--demo" : "--snap");

        // Tek kopya: ikinci açılış var olan pencereyi öne getirir
        // (--restart: önceki kopyanın kapanmasını birkaç saniye bekle)
        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Triggo.Show.v1");
        if (snapIdx < 0)
        {
            _mutex = new Mutex(false, "Triggo.SingleInstance.v1");
            bool first;
            try { first = _mutex.WaitOne(e.Args.Contains("--restart") ? 6000 : 0); }
            catch (AbandonedMutexException) { first = true; }
            if (!first)
            {
                // Zaten açık: masaüstü kısayolundan geldiyse makroyu çalıştırmasını, yoksa pencereyi göstermesini iste
                if (RunArg(e.Args) is { } id) SendCommand("run " + id);
                else _showSignal.Set();
                Shutdown();
                return;
            }
        }

        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) =>
        {
            Store.Log("UI hatası: " + ex.Exception);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Store.Log("Kritik hata: " + ex.ExceptionObject);

        Store.ReadOnly = snapIdx >= 0;
        Store.Load();
        Loc.SetLanguage(e.Args.Contains("--en") ? "en" : LangArg(e.Args) ?? Store.Settings.Language);
        if (Store.Settings.StartWithWindows) Store.ApplyStartup(); // exe taşındıysa yolu güncelle

        // Tema: --light / --dark (görüntü alma için) ya da ayardaki seçim
        UI.Theme.Apply(e.Args.Contains("--light") ? "light" : e.Args.Contains("--dark") ? "dark" : Store.Settings.Theme);
        if (snapIdx < 0) UI.Theme.FollowSystem(() => Store.Settings.Theme);

        Triggers = new TriggerHost();
        Voice.Heard += phrase =>
        {
            Triggers.OnVoice(phrase);
            if (Store.Settings.VoiceShowHeard) Dispatcher.BeginInvoke(() => Notify("🎤 Triggo", Loc.F("Duydum: “{0}”", "Heard: “{0}”", phrase)));
        };
        Voice.Rebuilt += () => Dispatcher.BeginInvoke(() => Triggers.Rebuild());
        Triggers.Rebuild();
        Store.Changed += () => { Triggers.Rebuild(); SyncShortcuts(); };

        Engine.Notice += (title, msg, error) => Dispatcher.BeginInvoke(() =>
        {
            if (error || Store.Settings.ShowNotifications || title == "Triggo")
                Notify(error ? "⚠ " + title : title, msg, error);
        });

        _window = new MainWindow();
        if (snapIdx >= 0)
        {
            // Ekrana dokunmadan arayüz görüntüleri üret (README ve test için)
            var dir = snapIdx + 1 < e.Args.Length ? e.Args[snapIdx + 1] : "screenshots";
            _ = demo ? _window.RunDemos(dir) : _window.RunSnapshots(dir);
            return;
        }

        CreateTray();
        var runId = RunArg(e.Args);
        if (!e.Args.Contains("--tray") && runId == null) _window.Show();
        SyncShortcuts(); // exe taşındıysa kısayolları güncelle
        if (runId != null)
        {
            var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
            t.Tick += (_, _) => { t.Stop(); RunById(runId); };
            t.Start();
        }

        new Thread(() =>
        {
            while (_showSignal.WaitOne()) Dispatcher.BeginInvoke(ShowMain);
        }) { IsBackground = true }.Start();
        StartPipe();
    }

    // ---------------- Kısayoldan çalıştırma ----------------

    static string? RunArg(string[] args)
    {
        var i = Array.IndexOf(args, "--run");
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    static string PipeName => "Triggo.Cmd.v1." + (System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);

    /// <summary>Çalışan kopyaya komut gönderir. Kanal sadece aynı kullanıcıya açıktır.</summary>
    static void SendCommand(string cmd)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
            c.Connect(2000);
            using var w = new StreamWriter(c);
            w.WriteLine(cmd);
        }
        catch { _showSignal?.Set(); }
    }

    void StartPipe()
    {
        new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1);
                    server.WaitForConnection();
                    using var r = new StreamReader(server);
                    var line = (r.ReadLine() ?? "").Trim();
                    if (line.StartsWith("run ", StringComparison.Ordinal)) Dispatcher.BeginInvoke(() => RunById(line[4..].Trim()));
                }
                catch (Exception ex) { Store.Log("Komut kanalı: " + ex.Message); Thread.Sleep(1000); }
            }
        }) { IsBackground = true, Name = "Triggo: komut kanalı" }.Start();
    }

    /// <summary>Kısayola tıklandı: makroyu (koşullarıyla) çalıştır; çalışamıyorsa nedenini söyle.</summary>
    static void RunById(string arg)
    {
        if (!Guid.TryParse(arg, out var id) || Store.Find(id) is not { } m)
        {
            Notify("Triggo", Loc.S("Bu kısayolun makrosu bulunamadı (silinmiş olabilir).", "This shortcut's macro was not found (it may have been deleted)."), true);
            return;
        }
        if (Store.Settings.PauseAll) { Notify(m.Name, Loc.S("Makrolar duraklatıldı. Tepsi menüsünden sürdürebilirsin.", "Macros are paused. Resume them from the tray menu."), true); return; }
        if (!m.Enabled) { Notify(m.Name, Loc.S("Bu makro kapalı. Triggo'da anahtarını aç.", "This macro is off. Turn it on in Triggo."), true); return; }
        Engine.Fire(m, new FireContext());
    }

    static void SyncShortcuts()
    {
        try
        {
            Shortcuts.Sync(UI.MacroIcon.Ensure);
            UI.MacroIcon.Clean(Store.Macros.Where(m => m.Trigger?.Kind == "shortcut").Select(m => m.Id));
        }
        catch (Exception ex) { Store.Log("Kısayollar: " + ex.Message); }
    }

    /// <summary>--lang de gibi (görüntü almak için).</summary>
    static string? LangArg(string[] args)
    {
        var i = Array.IndexOf(args, "--lang");
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public void ShowMain()
    {
        if (_window == null) return;
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true; _window.Topmost = false;
    }

    // ---------------- Bildirim alanı simgesi ----------------

    void CreateTray()
    {
        var icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application;
        _tray = new WF.NotifyIcon { Icon = icon, Text = "Triggo", Visible = true };
        _tray.MouseClick += (_, a) => { if (a.Button == WF.MouseButtons.Left) ShowMain(); };
        _tray.ContextMenuStrip = new WF.ContextMenuStrip { ShowImageMargin = false, Renderer = new TrayRenderer() };
        _tray.ContextMenuStrip.Opening += (_, _) => BuildTrayMenu();
        BuildTrayMenu();
    }

    void BuildTrayMenu()
    {
        var menu = _tray!.ContextMenuStrip!;
        menu.Items.Clear();
        menu.Items.Add(Loc.S("Triggo'yu aç", "Open Triggo"), null, (_, _) => ShowMain());

        var runnable = Store.Macros.Where(m => m.IsComplete).Take(15).ToList();
        if (runnable.Count > 0)
        {
            var run = new WF.ToolStripMenuItem(Loc.S("Çalıştır", "Run"));
            foreach (var m in runnable)
            {
                var macro = m;
                run.DropDownItems.Add(m.Name, null, (_, _) => Engine.Fire(macro, new FireContext { Manual = true }));
            }
            menu.Items.Add(run);
        }

        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add(Store.Settings.PauseAll ? Loc.S("▶  Makroları sürdür", "▶  Resume macros") : Loc.S("⏸  Tümünü duraklat", "⏸  Pause all"),
            null, (_, _) => SetPaused(!Store.Settings.PauseAll));
        menu.Items.Add(Loc.S("■  Çalışanları durdur", "■  Stop running"), null, (_, _) => Engine.StopAll());
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add(Loc.S("Çıkış", "Exit"), null, (_, _) => ExitApp());
    }

    public static event Action? PausedChanged;

    public static void SetPaused(bool paused)
    {
        Store.Settings.PauseAll = paused;
        Store.SaveSettings();
        Triggers.Rebuild();
        PausedChanged?.Invoke();
    }

    public static void Notify(string title, string text, bool error = false)
    {
        if (_tray == null || string.IsNullOrWhiteSpace(text)) return;
        _tray.ShowBalloonTip(3000, title, text, error ? WF.ToolTipIcon.Warning : WF.ToolTipIcon.None);
    }

    public static void ExitApp()
    {
        Engine.StopAll();
        Voice.Shutdown();
        Triggers?.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        Current.Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_tray != null) _tray.Visible = false;
        _mutex?.Dispose();
        base.OnExit(e);
    }

    /// <summary>Tepsi menüsü için koyu tema.</summary>
    sealed class TrayRenderer : WF.ToolStripProfessionalRenderer
    {
        // Renkler her çizimde temaya göre seçilir
        static System.Drawing.Color Bg => UI.Theme.IsLight ? System.Drawing.Color.FromArgb(255, 255, 255) : System.Drawing.Color.FromArgb(28, 31, 42);
        static System.Drawing.Color Hover => UI.Theme.IsLight ? System.Drawing.Color.FromArgb(234, 236, 243) : System.Drawing.Color.FromArgb(44, 49, 66);
        static System.Drawing.Color Line => UI.Theme.IsLight ? System.Drawing.Color.FromArgb(214, 219, 230) : System.Drawing.Color.FromArgb(54, 61, 82);

        public TrayRenderer() : base(new Colors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(WF.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = UI.Theme.IsLight ? System.Drawing.Color.FromArgb(21, 25, 36) : System.Drawing.Color.FromArgb(236, 238, 245);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(WF.ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = System.Drawing.Color.FromArgb(140, 147, 168);
            base.OnRenderArrow(e);
        }

        sealed class Colors : WF.ProfessionalColorTable
        {
            public override System.Drawing.Color ToolStripDropDownBackground => Bg;
            public override System.Drawing.Color MenuBorder => Line;
            public override System.Drawing.Color MenuItemBorder => Hover;
            public override System.Drawing.Color MenuItemSelected => Hover;
            public override System.Drawing.Color MenuItemSelectedGradientBegin => Hover;
            public override System.Drawing.Color MenuItemSelectedGradientEnd => Hover;
            public override System.Drawing.Color SeparatorDark => Line;
            public override System.Drawing.Color SeparatorLight => Bg;
            public override System.Drawing.Color ImageMarginGradientBegin => Bg;
            public override System.Drawing.Color ImageMarginGradientMiddle => Bg;
            public override System.Drawing.Color ImageMarginGradientEnd => Bg;
        }
    }
}
