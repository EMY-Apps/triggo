using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Triggo.Native;

namespace Triggo.Core;

/// <summary>Makroları çalıştırır: koşulları kontrol eder, eylemleri sırayla uygular.</summary>
public static class Engine
{
    /// <summary>(makro id, çalışıyor mu) — arka plan iş parçacığından gelir.</summary>
    public static event Action<Guid, bool>? RunningChanged;
    /// <summary>(başlık, mesaj, hata mı)</summary>
    public static event Action<string, string, bool>? Notice;

    static readonly ConcurrentDictionary<Guid, CancellationTokenSource> Running = new();

    /// <summary>Makronun kendi pano yazması "bir şey kopyalanınca" tetikleyicisini döngüye sokmasın.</summary>
    static long _lastClipboardWrite;
    public static bool RecentlyWroteClipboard => Environment.TickCount64 - Interlocked.Read(ref _lastClipboardWrite) < 1500;
    static void MarkClipboard() => Interlocked.Exchange(ref _lastClipboardWrite, Environment.TickCount64);

    /// <summary>Çalışan makronun değişkenleri ({surucu}, {dosya}…) ve iç içe makro derinliği.</summary>
    [ThreadStatic] static Dictionary<string, string>? _vars;
    [ThreadStatic] static int _depth;
    [ThreadStatic] static Guid _current;

    /// <summary>(makro id, adım sırası): düzenleyici o an yapılan adımı vurgular. Arka plan iş parçacığından gelir.</summary>
    public static event Action<Guid, int>? StepChanged;

    static readonly ConcurrentDictionary<Guid, long> LastStart = new();

    public static bool IsRunning(Guid id) => Running.ContainsKey(id);

    public static void Fire(Macro m, FireContext ctx)
    {
        if (!ctx.Manual && (Store.Settings.PauseAll || !m.Enabled)) return;
        if (Running.ContainsKey(m.Id))
        {
            // Zaten çalışıyor: makronun ayrıntılı ayarına göre davran.
            // "auto": "Tekrarla" içeren makro tetikleyici tekrar gelince durur (aç / kapa gibi), diğerleri yok sayılır.
            var mode = m.WhenRunning;
            if (mode is not ("ignore" or "stop" or "restart")) mode = m.Actions.Any(a => a.Kind == "repeat") ? "stop" : "ignore";
            if (mode == "ignore") return;
            Stop(m.Id);
            if (mode == "restart")
                Task.Run(async () =>
                {
                    for (var i = 0; i < 150 && Running.ContainsKey(m.Id); i++) await Task.Delay(20);
                    if (!Running.ContainsKey(m.Id)) Start(m, ctx);
                });
            return;
        }
        // Bekleme süresi: iki çalışma arasında en az şu kadar saniye
        if (!ctx.Manual && !ctx.Test && m.CooldownSec > 0 && LastStart.TryGetValue(m.Id, out var last)
            && Environment.TickCount64 - last < m.CooldownSec * 1000L) return;
        Start(m, ctx);
    }

    static void Start(Macro m, FireContext ctx)
    {
        var cts = new CancellationTokenSource();
        if (!Running.TryAdd(m.Id, cts)) return;
        var snapshot = m.Clone();

        var thread = new Thread(() =>
        {
            var announced = false;
            try
            {
                // Koşullar hemen, arka planda kontrol edilir: ekranda yazı arama gibi yavaş koşullar arayüzü dondurmasın
                if (!ctx.Test && !ConditionsMet(snapshot)) return;
                announced = true;
                LastStart[snapshot.Id] = Environment.TickCount64;
                RunningChanged?.Invoke(snapshot.Id, true);
                if (snapshot.NotifyOnRun) Notice?.Invoke(snapshot.Name, Loc.S("Çalışıyor…", "Running…"), false);
                _current = snapshot.Id;
                _vars = new Dictionary<string, string>(ctx.Vars, StringComparer.OrdinalIgnoreCase);
                Execute(snapshot, ctx, cts.Token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Store.Log($"{snapshot.Name}: {ex}");
                Notice?.Invoke(snapshot.Name, ex.Message, true);
            }
            finally
            {
                Running.TryRemove(snapshot.Id, out _);
                cts.Dispose();
                if (announced) RunningChanged?.Invoke(snapshot.Id, false);
            }
        }) { IsBackground = true, Name = "Triggo: " + snapshot.Name };
        thread.SetApartmentState(ApartmentState.MTA); // UI Automation için önerilen
        thread.Start();
    }

    public static void Stop(Guid id) { if (Running.TryGetValue(id, out var c)) c.Cancel(); }
    public static void StopAll() { foreach (var c in Running.Values) c.Cancel(); }

    // ---------------- Koşullar ----------------

    public static bool ConditionsMet(Macro m) => m.Conditions.All(Check);

    /// <summary>Yavaş olabilecek koşullar (ekranı okumak, süreç listesi, pano, disk) hariç hızlı kontrol.
    /// Klavye dinleyicisi tuşu yutup yutmayacağına bununla karar verir; tam kontrol makro başlarken yapılır.</summary>
    static readonly HashSet<string> SlowConditions = new() { "processRunning", "textVisible", "clipboardHas", "fileExists", "settingIs", "wifiIs", "levelIs" };
    public static bool QuickConditionsMet(Macro m) => m.Conditions.All(c => SlowConditions.Contains(c.Kind) || Check(c));

    static bool Check(Step c)
    {
        var now = DateTime.Now;
        var r = c.Kind switch
        {
            "activeApp" => AppMatches(Win32.ForegroundProcessName(), c.Get("app")),
            "windowTitle" => Win32.WindowTitle(Win32.GetForegroundWindow()).Contains(c.Get("text"), StringComparison.CurrentCultureIgnoreCase),
            "processRunning" => IsProcessRunning(c.Get("app")),
            "timeBetween" => InRange(now.TimeOfDay, ParseTime(c.Get("from", "00:00")), ParseTime(c.Get("to", "23:59"))),
            "weekdays" => c.Get("days", "1234567").Contains(DayDigit(now)),
            "clipboardHas" => ClipboardText().Contains(c.Get("text"), StringComparison.CurrentCultureIgnoreCase),
            "fileExists" => PathExists(c.Get("path")),
            "onPower" => System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online,
            "textVisible" => TextFinder.IsVisible(Expand(c.Get("text")), c.Get("app")),
            "settingIs" => SystemCtl.Snapshot(new[] { c.Get("what", "wifi") }).TryGetValue(c.Get("what", "wifi"), out var st) && st == c.Get("state", "on"),
            "wifiIs" => string.Equals(SystemCtl.WifiNetwork(), c.Get("name").Trim(), StringComparison.CurrentCultureIgnoreCase),
            "levelIs" => LevelIs(c),
            _ => true,
        };
        return c.Negate ? !r : r;
    }

    static bool LevelIs(Step c)
    {
        int? level = c.Get("what", "battery") switch
        {
            "volume" => SystemCtl.Volume(),
            "brightness" => SystemCtl.Brightness(),
            _ => SystemCtl.BatteryPercent(),
        };
        if (level is not { } v) return false; // pil / parlaklık yoksa koşul sağlanmaz
        var limit = c.GetInt("percent", 30);
        return c.Get("cmp", "below") == "above" ? v > limit : v < limit;
    }

    static bool PathExists(string path)
    {
        path = Environment.ExpandEnvironmentVariables(Expand(path).Trim().Trim('"'));
        return path.Length > 0 && (File.Exists(path) || Directory.Exists(path));
    }

    public static char DayDigit(DateTime d) => (char)('1' + ((int)d.DayOfWeek + 6) % 7);

    public static TimeSpan ParseTime(string s) =>
        TimeSpan.TryParse(s, CultureInfo.InvariantCulture, out var t) ? t : TimeSpan.Zero;

    static bool InRange(TimeSpan now, TimeSpan from, TimeSpan to) =>
        from <= to ? now >= from && now <= to : now >= from || now <= to; // gece yarısını geçen aralık

    /// <summary>"C:\...\uygulama.exe" / "Uygulama.exe" / "uygulama" → "uygulama"</summary>
    public static string NormalizeApp(string app)
    {
        app = app.Trim().Trim('"');
        if (app.Length == 0) return "";
        app = Path.GetFileName(app);
        return app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? app[..^4] : app;
    }

    public static bool AppMatches(string processName, string app) =>
        app.Length > 0 && string.Equals(processName, NormalizeApp(app), StringComparison.OrdinalIgnoreCase);

    static bool IsProcessRunning(string app)
    {
        var ps = Process.GetProcessesByName(NormalizeApp(app));
        foreach (var p in ps) p.Dispose();
        return ps.Length > 0;
    }

    // ---------------- Eylemler ----------------

    static void Execute(Macro m, FireContext ctx, CancellationToken ct)
    {
        if (ctx.Manual) Thread.Sleep(450); // pencere küçülürken hedefe odak geçsin
        if (ctx.EraseChars > 0)
        {
            Thread.Sleep(40);
            InputSim.WaitModifiersReleased();
            InputSim.Backspace(ctx.EraseChars);
        }
        RunSteps(m.Actions, ct);
    }

    /// <summary>Adımları sırayla yapar. "Tekrarla" adımı, kendinden önceki adımları (bir önceki "Tekrarla"ya kadar) yeniden yapar.</summary>
    static void RunSteps(IList<Step> steps, CancellationToken ct)
    {
        var blockStart = 0;
        for (var i = 0; i < steps.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var a = steps[i];
            if (a.Kind == "repeat")
            {
                var block = steps.Skip(blockStart).Take(i - blockStart).ToList();
                var times = a.GetInt("times", 0);
                if (block.Count > 0 && !a.GetBool("_off"))
                    for (var r = 0; times <= 0 || r < times; r++)
                        for (var j = 0; j < block.Count; j++)
                        {
                            ct.ThrowIfCancellationRequested();
                            if (RunStep(block[j], blockStart + j, ct)) Sleep(25, ct);
                        }
                blockStart = i + 1;
                continue;
            }
            if (RunStep(a, i, ct)) Sleep(70, ct);
        }
    }

    /// <summary>
    /// Bir adımı, ayrıntılı ortak ayarlarıyla birlikte yapar: "_off" (adımı atla), "_delay" (önce bekle, sn),
    /// "_err" = "continue" (hata olursa makroyu durdurma). Adım atlandıysa false döner.
    /// </summary>
    static bool RunStep(Step a, int index, CancellationToken ct)
    {
        if (a.GetBool("_off")) return false;
        if (_depth == 0) StepChanged?.Invoke(_current, index);
        var pre = ParseNum(a.Get("_delay"), 0);
        if (pre > 0) Sleep((int)(pre * 1000), ct);
        if (a.Get("_err") != "continue") { RunAction(a, ct); return true; }
        try { RunAction(a, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { Store.Log($"{a.Kind} (devam edildi): {ex.Message}"); }
        return true;
    }

    static void Sleep(int ms, CancellationToken ct)
    {
        if (ct.WaitHandle.WaitOne(ms)) ct.ThrowIfCancellationRequested();
    }

    static int Delay => Math.Clamp(Store.Settings.TypingDelayMs, 0, 200);

    static void RunAction(Step a, CancellationToken ct)
    {
        switch (a.Kind)
        {
            case "typeText":
                InputSim.WaitModifiersReleased();
                if (a.Get("method", "type") == "paste") PasteText(Expand(a.Get("text")), ct);
                else InputSim.TypeText(Expand(a.Get("text")), Delay);
                if (a.GetBool("enter")) InputSim.Tap(InputSim.VK_RETURN);
                break;

            case "typeSecret":
                var pass = Secret.Unprotect(a.Get("secret"));
                if (pass.Length == 0) throw new InvalidOperationException(Loc.S("Şifre girilmemiş", "No password set"));
                InputSim.WaitModifiersReleased();
                InputSim.TypeText(pass, Delay);
                if (a.GetBool("enter", true)) InputSim.Tap(InputSim.VK_RETURN);
                break;

            case "pressKeys":
                InputSim.WaitModifiersReleased();
                for (var i = 0; i < Math.Clamp(a.GetInt("times", 1), 1, 500); i++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (i > 0) Sleep(Math.Clamp(a.GetInt("gap", 30), 0, 60000), ct);
                    InputSim.PressCombo(a.Get("keys"));
                }
                break;

            case "click":
            {
                var here = a.Get("where", "point") == "here";
                var (x, y) = here ? InputSim.CursorPos() : InputSim.ParsePoint(a.Get("point"));
                InputSim.WaitModifiersReleased();
                var clicks = Math.Clamp(a.GetInt("times", 1), 1, 10000);
                for (var i = 0; i < clicks; i++)
                {
                    if (i > 0) Sleep(Math.Clamp(a.GetInt("gap", 100), 0, 60000), ct);
                    InputSim.Click(x, y, a.Get("how", "left"), !here && a.GetBool("back", true) && i == clicks - 1);
                }
                break;
            }

            case "scroll":
                var notches = Math.Clamp(a.GetInt("amount", 3), 1, 200);
                InputSim.Scroll(a.Get("dir", "down") == "up" ? notches : -notches);
                break;

            case "clickText":
                TextFinder.ClickText(a.Get("text"), a.Get("app"), ParseNum(a.Get("wait", "10"), 10), a.Get("method", "smart"), ct);
                break;

            case "openApp":
                OpenApp(a, ct);
                break;

            case "openUrl":
                var url = a.Get("url").Trim();
                if (!url.Contains("://")) url = "https://" + url;
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
                break;

            case "focusApp":
                var hwnd = WaitForWindow(a.Get("app"), ParseNum(a.Get("wait", "5"), 5), ct);
                if (hwnd == IntPtr.Zero) throw new InvalidOperationException(Loc.F("{0} penceresi bulunamadı", "{0} window not found", a.Get("app")));
                Win32.ForceForeground(hwnd);
                Sleep(200, ct);
                break;

            case "wait":
                Sleep((int)(ParseNum(a.Get("seconds", "1"), 1) * 1000), ct);
                break;

            case "runCommand":
                if (a.GetBool("output"))
                {
                    var output = RunPowerShellOutput(Expand(a.Get("cmd")), ct);
                    SetVar("cikti", output);
                    SetVar("output", output);
                }
                else RunPowerShell(Expand(a.Get("cmd")), a.GetBool("hidden", true));
                break;

            case "clipboard":
                SetClipboard(Expand(a.Get("text")));
                break;

            case "notify":
                Notice?.Invoke(a.Get("title").Length > 0 ? Expand(a.Get("title")) : "Triggo", Expand(a.Get("text")), false);
                break;

            case "media":
                var vk = a.Get("cmd", "playpause") switch
                {
                    "next" => 0xB0, "prev" => 0xB1, "volup" => 0xAF, "voldown" => 0xAE, "mute" => 0xAD, _ => 0xB3,
                };
                for (var i = 0; i < Math.Clamp(a.GetInt("times", 1), 1, 100); i++) { InputSim.Tap(vk); Thread.Sleep(30); }
                break;

            case "system":
                switch (a.Get("cmd", "lock"))
                {
                    case "lock": Win32.LockWorkStation(); break;
                    case "monitorOff": Win32.PostMessage(new IntPtr(0xFFFF), 0x0112, new IntPtr(0xF170), new IntPtr(2)); break;
                    case "desktop": InputSim.WaitModifiersReleased(); InputSim.PressCombo("Win + D"); break;
                    case "sleep": SetSuspendState(false, false, false); break;
                    case "restart": Shutdown("/r /t 0"); break;
                    case "shutdown": Shutdown("/s /t 0"); break;
                }
                break;

            case "holdKey":
            {
                var keys = InputSim.ParseKeys(a.Get("keys"));
                if (keys.Count == 0) throw new ArgumentException(Loc.F("Tuş anlaşılamadı: {0}", "Unknown key: {0}", a.Get("keys")));
                switch (a.Get("mode", "hold"))
                {
                    case "down": foreach (var k in keys) InputSim.KeyDown(k); break;
                    case "up": foreach (var k in Enumerable.Reverse(keys)) InputSim.KeyUp(k); break;
                    default:
                        foreach (var k in keys) InputSim.KeyDown(k);
                        try { Sleep((int)(ParseNum(a.Get("seconds", "2"), 2) * 1000), ct); }
                        finally { foreach (var k in Enumerable.Reverse(keys)) InputSim.KeyUp(k); }
                        break;
                }
                break;
            }

            case "transformText":
            {
                var sel = CopySelection(ct, out var old);
                SetClipboard(Transform(sel, a.Get("cmd", "upper")));
                InputSim.PressCombo("Ctrl + V");
                Sleep(300, ct);
                SetClipboard(old);
                break;
            }

            case "translate":
            {
                var text = Expand(a.Get("text"));
                string? old = null;
                if (text.Trim().Length == 0) { text = CopySelection(ct, out var prev); old = prev; }
                string result;
                try { result = Translator.TranslateAsync(text, a.Get("to", "en"), a.Get("from", "auto"), ct).GetAwaiter().GetResult(); }
                catch { if (old != null) SetClipboard(old); throw; }
                SetVar("ceviri", result);
                SetVar("translation", result);
                switch (a.Get("output", "replace"))
                {
                    case "clipboard":
                        SetClipboard(result);
                        break;
                    case "notify":
                        if (old != null) SetClipboard(old);
                        Notice?.Invoke(Loc.S("Çeviri", "Translation"), result, false);
                        break;
                    default: // seçimin yerine (seçim yoksa imlecin olduğu yere) yapıştır, panoyu eski hâline getir
                        PasteText(result, ct);
                        if (old != null) SetClipboard(old);
                        break;
                }
                break;
            }

            case "moveMouse":
            {
                var (px, py) = InputSim.ParsePoint(a.Get("point"));
                if (a.Get("mode", "abs") == "rel") { var (cx, cy) = InputSim.CursorPos(); InputSim.MoveTo(cx + px, cy + py); }
                else InputSim.MoveTo(px, py);
                break;
            }

            case "drag":
            {
                var (x1, y1) = InputSim.ParsePoint(a.Get("from"));
                var (x2, y2) = InputSim.ParsePoint(a.Get("to"));
                InputSim.WaitModifiersReleased();
                InputSim.Drag(x1, y1, x2, y2, Math.Clamp(a.GetInt("ms", 400), 50, 10000));
                break;
            }

            case "screenshot":
                Screenshot(a);
                break;

            case "window":
                ArrangeWindow(a, ct);
                break;

            case "closeApp":
            {
                var name = NormalizeApp(a.Get("app"));
                foreach (var p in Process.GetProcessesByName(name))
                    using (p)
                    {
                        if (p.Id == Environment.ProcessId) continue;
                        try { if (a.GetBool("force")) p.Kill(); else p.CloseMainWindow(); } catch { }
                    }
                break;
            }

            case "waitText":
            {
                var target = Expand(a.Get("text"));
                var appear = a.Get("mode", "appear") != "disappear";
                var until = DateTime.Now.AddSeconds(Math.Max(1, ParseNum(a.Get("wait", "60"), 60)));
                while (TextFinder.IsVisible(target, a.Get("app")) != appear)
                {
                    if (DateTime.Now >= until)
                    {
                        if (a.GetBool("go")) break;
                        throw new TimeoutException(appear ? Loc.F("“{0}” yazısı görünmedi", "“{0}” did not appear", target)
                                                          : Loc.F("“{0}” yazısı kaybolmadı", "“{0}” did not disappear", target));
                    }
                    Sleep(400, ct);
                }
                break;
            }

            case "confirm":
            {
                var q = Expand(a.Get("text"));
                if (q.Length == 0) q = Loc.S("Devam edilsin mi?", "Continue?");
                var res = System.Windows.MessageBox.Show(q, "Triggo", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question,
                    System.Windows.MessageBoxResult.Yes, System.Windows.MessageBoxOptions.DefaultDesktopOnly);
                if (res != System.Windows.MessageBoxResult.Yes) throw new OperationCanceledException();
                break;
            }

            case "runMacro":
            {
                var target = FindMacro(a.Get("macro"));
                if (_depth >= 8) throw new InvalidOperationException(Loc.S("Makrolar birbirini sonsuz döngüde çağırıyor", "Macros are calling each other in a loop"));
                _depth++;
                try { RunSteps(target.Actions, ct); }
                finally { _depth--; }
                break;
            }

            case "toggleMacro":
            {
                var mode = a.Get("mode", "toggle");
                string? name = null;
                var enabled = false;
                var ok = Guid.TryParse(a.Get("macro"), out var id);
                OnUi(() =>
                {
                    var t = ok ? Store.Find(id) : null;
                    if (t == null) return;
                    t.Enabled = mode switch { "on" => true, "off" => false, _ => !t.Enabled };
                    name = t.Name;
                    enabled = t.Enabled;
                    Store.SaveMacros();
                });
                if (name == null) throw new InvalidOperationException(Loc.S("Seçilen makro bulunamadı (silinmiş olabilir)", "The selected macro was not found"));
                Notice?.Invoke(name, enabled ? Loc.S("Açıldı", "Turned on") : Loc.S("Kapatıldı", "Turned off"), false);
                break;
            }

            case "writeFile":
            {
                var path = Environment.ExpandEnvironmentVariables(Expand(a.Get("path")).Trim().Trim('"'));
                if (path.Length == 0) throw new InvalidOperationException(Loc.S("Dosya seçilmedi", "No file selected"));
                var dir = Path.GetDirectoryName(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var content = Expand(a.Get("text"));
                if (a.Get("mode", "append") == "overwrite") File.WriteAllText(path, content);
                else File.AppendAllText(path, content + Environment.NewLine);
                break;
            }

            case "playSound":
                PlaySound(a, ct);
                break;

            // --- Windows ayarları ---
            case "setWifi":
                if (!SystemCtl.SetRadio("wifi", a.Get("mode", "off")))
                    throw new InvalidOperationException(Loc.S("Wi-Fi değiştirilemedi (Wi-Fi kartı yok ya da Windows izin vermedi)", "Couldn't change Wi-Fi (no adapter, or Windows denied it)"));
                break;
            case "setBluetooth":
                if (!SystemCtl.SetRadio("bluetooth", a.Get("mode", "on")))
                    throw new InvalidOperationException(Loc.S("Bluetooth değiştirilemedi (Bluetooth yok ya da Windows izin vermedi)", "Couldn't change Bluetooth (none found, or Windows denied it)"));
                break;
            case "setVolume":
                switch (a.Get("mode", "set"))
                {
                    case "mute": SystemCtl.SetMuted(false, "on"); break;
                    case "unmute": SystemCtl.SetMuted(false, "off"); break;
                    case "toggle": SystemCtl.SetMuted(false, "toggle"); break;
                    default: SystemCtl.SetVolume(a.GetInt("percent", 50)); break;
                }
                break;
            case "setMic":
                SystemCtl.SetMuted(true, a.Get("mode", "toggle"));
                break;
            case "setBrightness":
                if (!SystemCtl.SetBrightness(a.GetInt("percent", 70)))
                    throw new InvalidOperationException(Loc.S("Bu ekran parlaklık ayarını desteklemiyor", "This screen doesn't support brightness control"));
                break;
            case "setTheme":
                SystemCtl.SetDarkMode(a.Get("mode", "toggle"));
                break;
            case "setPowerMode":
                SystemCtl.SetPowerMode(a.Get("mode", "balanced"));
                break;
            case "setWallpaper":
            {
                var file = Environment.ExpandEnvironmentVariables(Expand(a.Get("file")).Trim().Trim('"'));
                if (!File.Exists(file) || !SystemCtl.SetWallpaper(Path.GetFullPath(file)))
                    throw new InvalidOperationException(Loc.S("Resim bulunamadı ya da ayarlanamadı", "Picture not found or couldn't be set"));
                break;
            }
            case "wifiConnect":
                SystemCtl.WifiConnect(Expand(a.Get("name")).Trim());
                break;

            default:
                throw new NotSupportedException(Loc.F("Bilinmeyen eylem: {0}", "Unknown action: {0}", a.Kind));
        }
    }

    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);

    static double ParseNum(string s, double def)
    {
        s = s.Replace(',', '.');
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v >= 0 ? v : def;
    }

    static void OpenApp(Step a, CancellationToken ct)
    {
        var path = Environment.ExpandEnvironmentVariables(Expand(a.Get("path")).Trim().Trim('"'));
        if (path.Length == 0) throw new InvalidOperationException(Loc.S("Uygulama seçilmedi", "No app selected"));
        var psi = new ProcessStartInfo(path) { UseShellExecute = true };
        var args = Expand(a.Get("args"));
        if (args.Length > 0) psi.Arguments = args;
        psi.WindowStyle = a.Get("state", "normal") switch { "max" => ProcessWindowStyle.Maximized, "min" => ProcessWindowStyle.Minimized, _ => ProcessWindowStyle.Normal };
        if (a.GetBool("admin")) psi.Verb = "runas";
        if (File.Exists(path)) psi.WorkingDirectory = Path.GetDirectoryName(path) ?? "";
        using var p = Process.Start(psi);
        if (!a.GetBool("wait", true)) return;
        // Bazı uygulamalar (Mağaza uygulamaları ve bazı yerleşik Windows uygulamaları) başka bir süreçte açılır: ada göre bekle
        var hwnd = WaitForWindow(Path.GetFileNameWithoutExtension(path), 12, ct);
        if (hwnd != IntPtr.Zero)
        {
            if (a.Get("state", "normal") != "min") Win32.ForceForeground(hwnd);
            Sleep(500, ct);
        }
        else Sleep(1500, ct);
    }

    public static IntPtr WaitForWindow(string app, double seconds, CancellationToken ct)
    {
        var until = DateTime.Now.AddSeconds(seconds);
        do
        {
            var h = TextFinder.WindowOf(app);
            if (h != IntPtr.Zero) return h;
            Sleep(250, ct);
        } while (DateTime.Now < until);
        return IntPtr.Zero;
    }

    static void RunPowerShell(string cmd, bool hidden)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(cmd));
        var psi = new ProcessStartInfo("powershell.exe", (hidden ? "" : "-NoExit ") + "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded)
        {
            UseShellExecute = !hidden,
            CreateNoWindow = hidden,
            WindowStyle = hidden ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
        };
        Process.Start(psi)?.Dispose();
    }

    /// <summary>Komutu çalıştırır, bitmesini bekler ve yazdığı metni döndürür (en fazla 5 dakika).</summary>
    static string RunPowerShellOutput(string cmd, CancellationToken ct)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes("[Console]::OutputEncoding=[Text.Encoding]::UTF8\n" + cmd));
        var psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -EncodedCommand " + encoded)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8,
        };
        using var p = Process.Start(psi)!;
        var read = p.StandardOutput.ReadToEndAsync();
        var until = DateTime.Now.AddMinutes(5);
        while (!p.WaitForExit(100))
        {
            if (ct.IsCancellationRequested || DateTime.Now > until) { try { p.Kill(true); } catch { } ct.ThrowIfCancellationRequested(); break; }
        }
        return read.Wait(2000) ? read.Result.TrimEnd() : "";
    }

    /// <summary>Metni pano üzerinden yapıştırır (uzun metin, emoji, her dil); eski pano içeriği geri konur.</summary>
    /// <summary>Seçili metni Ctrl + C ile alır; panonun önceki içeriği <paramref name="old"/>'a. Seçim yoksa hata verir.</summary>
    static string CopySelection(CancellationToken ct, out string old)
    {
        InputSim.WaitModifiersReleased();
        old = ClipboardText();
        SetClipboard("");
        InputSim.PressCombo("Ctrl + C");
        var sel = "";
        for (var i = 0; i < 20 && sel.Length == 0; i++) { Sleep(50, ct); sel = ClipboardText(); }
        if (sel.Length == 0)
        {
            SetClipboard(old);
            throw new InvalidOperationException(Loc.S("Seçili bir metin yok", "No text is selected"));
        }
        return sel;
    }

    static void PasteText(string text, CancellationToken ct)
    {
        if (text.Length == 0) return;
        var old = ClipboardText();
        SetClipboard(text);
        InputSim.PressCombo("Ctrl + V");
        Sleep(350, ct);
        SetClipboard(old);
    }

    static void Shutdown(string args) =>
        Process.Start(new ProcessStartInfo("shutdown.exe", args) { CreateNoWindow = true, UseShellExecute = false })?.Dispose();

    static Macro FindMacro(string id)
    {
        Macro? m = null;
        if (Guid.TryParse(id, out var g)) OnUi(() => m = Store.Find(g)?.Clone());
        return m ?? throw new InvalidOperationException(Loc.S("Seçilen makro bulunamadı (silinmiş olabilir)", "The selected macro was not found"));
    }

    static string ClipboardText()
    {
        var t = "";
        OnUi(() => t = System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : "");
        return t;
    }

    static void SetClipboard(string text)
    {
        MarkClipboard();
        OnUi(() =>
        {
            if (text.Length == 0) System.Windows.Clipboard.Clear();
            else System.Windows.Clipboard.SetText(text);
        });
    }

    /// <summary>Seçili metin dönüşümleri.</summary>
    public static string Transform(string s, string cmd)
    {
        var c = CultureInfo.CurrentCulture;
        var nl = s.Contains("\r\n") ? "\r\n" : "\n";
        switch (cmd)
        {
            case "upper": return s.ToUpper(c);
            case "lower": return s.ToLower(c);
            case "title": return c.TextInfo.ToTitleCase(s.ToLower(c));
            case "sentence":
            {
                var chars = s.ToLower(c).ToCharArray();
                var start = true;
                for (var i = 0; i < chars.Length; i++)
                {
                    if (start && char.IsLetter(chars[i])) { chars[i] = char.ToUpper(chars[i], c); start = false; }
                    else if (chars[i] is '.' or '!' or '?' or '\n') start = true;
                }
                return new string(chars);
            }
            case "trim":
                return string.Join(nl, s.Replace("\r\n", "\n").Split('\n').Select(l => Regex.Replace(l, @"[ \t]+", " ").Trim())).Trim();
            case "sort":
                return string.Join(nl, s.Replace("\r\n", "\n").Split('\n').Where(l => l.Trim().Length > 0)
                    .OrderBy(l => l, StringComparer.Create(c, true)));
            default: return s;
        }
    }

    static void Screenshot(Step a)
    {
        Rectangle rect;
        if (a.Get("area", "screen") == "window")
        {
            var r = Win32.VisibleRect(Win32.GetForegroundWindow());
            rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }
        else rect = System.Windows.Forms.SystemInformation.VirtualScreen;
        if (rect.Width <= 0 || rect.Height <= 0) throw new InvalidOperationException(Loc.S("Görüntü alınacak pencere yok", "Nothing to capture"));

        using var bmp = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(rect.Location, Point.Empty, rect.Size);

        var to = a.Get("to", "both");
        if (to != "clip")
        {
            var folder = Environment.ExpandEnvironmentVariables(Expand(a.Get("folder")).Trim().Trim('"'));
            if (folder.Length == 0) folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Triggo");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, $"Makro_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.png");
            bmp.Save(file, ImageFormat.Png);
            SetVar("dosya", file);
        }
        if (to != "file")
        {
            var h = bmp.GetHbitmap();
            try
            {
                MarkClipboard();
                OnUi(() => System.Windows.Clipboard.SetImage(System.Windows.Interop.Imaging.CreateBitmapSourceFromHBitmap(
                    h, IntPtr.Zero, System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions())));
            }
            finally { Win32.DeleteObject(h); }
        }
    }

    static void ArrangeWindow(Step a, CancellationToken ct)
    {
        var app = a.Get("app");
        var hwnd = app.Length == 0 ? Win32.GetForegroundWindow() : WaitForWindow(app, 3, ct);
        if (hwnd == IntPtr.Zero) throw new InvalidOperationException(Loc.F("{0} penceresi bulunamadı", "{0} window not found", app));
        const uint NoSize = 0x1, NoMove = 0x2, NoZOrder = 0x4, NoActivate = 0x10;
        switch (a.Get("cmd", "maximize"))
        {
            case "maximize": Win32.ShowWindow(hwnd, 3); break;
            case "minimize": Win32.ShowWindow(hwnd, 6); break;
            case "restore": Win32.ShowWindow(hwnd, 9); break;
            case "close": Win32.PostMessage(hwnd, 0x0010 /*WM_CLOSE*/, IntPtr.Zero, IntPtr.Zero); break;
            case "topmost":
                var onTop = ((long)Win32.GetWindowLongPtr(hwnd, -20 /*GWL_EXSTYLE*/) & 0x8 /*WS_EX_TOPMOST*/) != 0;
                Win32.SetWindowPos(hwnd, new IntPtr(onTop ? -2 : -1), 0, 0, 0, 0, NoSize | NoMove | NoActivate);
                Notice?.Invoke("Triggo", onTop ? Loc.S("Hep üstte: kapalı", "Always on top: off") : Loc.S("Hep üstte: açık", "Always on top: on"), false);
                break;
            case "center":
                if (Win32.IsIconic(hwnd)) Win32.ShowWindow(hwnd, 9);
                var vis = Win32.VisibleRect(hwnd);
                Win32.GetWindowRect(hwnd, out var full);
                var wa = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
                var w = vis.Right - vis.Left;
                var h = vis.Bottom - vis.Top;
                var x = wa.Left + (wa.Width - w) / 2 - (vis.Left - full.Left);
                var y = wa.Top + (wa.Height - h) / 2 - (vis.Top - full.Top);
                Win32.SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, NoSize | NoZOrder | NoActivate);
                break;
        }
    }

    static void PlaySound(Step a, CancellationToken ct)
    {
        var kind = a.Get("sound", "ding");
        if (kind != "file")
        {
            (kind switch { "alert" => System.Media.SystemSounds.Exclamation, "error" => System.Media.SystemSounds.Hand, _ => System.Media.SystemSounds.Asterisk }).Play();
            if (a.GetBool("wait")) Sleep(900, ct);
            return;
        }
        var file = Environment.ExpandEnvironmentVariables(Expand(a.Get("file")).Trim().Trim('"'));
        if (!File.Exists(file)) throw new FileNotFoundException(Loc.F("Ses dosyası bulunamadı: {0}", "Sound file not found: {0}", file));

        // MCI kendi iş parçacığında (STA) çalsın; beklenmiyorsa makro devam eder
        Exception? error = null;
        var done = new ManualResetEventSlim();
        var player = new Thread(() =>
        {
            var alias = "mk" + Guid.NewGuid().ToString("N")[..10];
            try
            {
                if (Win32.mciSendString($"open \"{file}\" type mpegvideo alias {alias}", null, 0, IntPtr.Zero) != 0)
                    throw new InvalidOperationException(Loc.S("Ses dosyası açılamadı", "Could not open the sound file"));
                Win32.mciSendString($"play {alias}", null, 0, IntPtr.Zero);
                var sb = new StringBuilder(32);
                var until = DateTime.Now.AddMinutes(30);
                do
                {
                    Thread.Sleep(150);
                    sb.Clear();
                    Win32.mciSendString($"status {alias} mode", sb, sb.Capacity, IntPtr.Zero);
                } while (sb.ToString() == "playing" && DateTime.Now < until && !ct.IsCancellationRequested);
            }
            catch (Exception ex) { error = ex; }
            finally
            {
                Win32.mciSendString($"close {alias}", null, 0, IntPtr.Zero);
                done.Set();
            }
        }) { IsBackground = true, Name = "Triggo ses" };
        player.SetApartmentState(ApartmentState.STA);
        player.Start();
        if (!a.GetBool("wait")) return;
        WaitHandle.WaitAny(new[] { done.WaitHandle, ct.WaitHandle });
        ct.ThrowIfCancellationRequested();
        if (error != null) throw error;
    }

    static void SetVar(string name, string value)
    {
        _vars ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        _vars[name] = value;
        var alias = name switch { "dosya" => "file", "surucu" => "drive", "file" => "dosya", "drive" => "surucu", _ => null };
        if (alias != null) _vars[alias] = value;
    }

    static void OnUi(Action act)
    {
        for (var i = 0; i < 5; i++)
        {
            try { System.Windows.Application.Current.Dispatcher.Invoke(act); return; }
            catch (COMException) { Thread.Sleep(60); } // pano meşgul
        }
    }

    /// <summary>Metindeki {tarih} {saat} {pano} gibi değişkenleri doldurur.</summary>
    public static string Expand(string s) => Expand(s, _vars);

    public static string Expand(string s, IReadOnlyDictionary<string, string>? vars)
    {
        if (!s.Contains('{')) return s;
        var now = DateTime.Now;
        var tr = CultureInfo.GetCultureInfo("tr-TR");
        s = s.Replace("{tarih}", now.ToString("dd.MM.yyyy"))
             .Replace("{date}", now.ToString("d", CultureInfo.CurrentCulture))
             .Replace("{saat}", now.ToString("HH:mm"))
             .Replace("{time}", now.ToString("t", CultureInfo.CurrentCulture))
             .Replace("{gun}", now.ToString("dddd", tr))
             .Replace("{day}", now.ToString("dddd", CultureInfo.CurrentCulture))
             .Replace("{kullanici}", Environment.UserName)
             .Replace("{user}", Environment.UserName);
        if (vars != null)
            foreach (var (k, v) in vars) s = s.Replace("{" + k + "}", v, StringComparison.OrdinalIgnoreCase);
        if (s.Contains("{pano}") || s.Contains("{clipboard}"))
        {
            var clip = "";
            OnUi(() => clip = System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : "");
            s = s.Replace("{pano}", clip).Replace("{clipboard}", clip);
        }
        return s;
    }
}
