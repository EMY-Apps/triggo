using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using Triggo.Native;
using static Triggo.Native.Win32;

namespace Triggo.Core;

/// <summary>
/// Tüm tetikleyicileri dinler: kısayol tuşları, yazılan kısaltmalar, fare tuşları,
/// uygulama açılış/kapanış, pencere değişimi, saat, aralık ve boşta kalma.
/// Sadece gerçekten kullanılan dinleyiciler kurulur (gereksiz hook yok).
/// </summary>
public sealed class TriggerHost : IDisposable
{
    readonly HwndSource _src;
    readonly DispatcherTimer _timer;
    readonly Dispatcher _ui;

    readonly Dictionary<int, List<Macro>> _hotkeys = new();
    int _nextId = 1;
    public HashSet<Guid> Conflicts { get; } = new();

    IntPtr _kbHook, _mouseHook, _fgHook;
    ChordMatcher? _chords;
    readonly DispatcherTimer _chordTimer;
    bool _clipListening;
    readonly List<FileSystemWatcher> _watchers = new();
    readonly Dictionary<string, DateTime> _fileSeen = new();
    readonly Microsoft.Win32.SessionSwitchEventHandler _sessionHandler;
    bool? _lastOnline, _lastNet;
    readonly HashSet<Guid> _lowFired = new();
    readonly HookProc _kbProc, _mouseProc;
    readonly WinEventProc _fgProc;

    List<Macro> _text = new(), _mouse = new(), _appStart = new(), _appClose = new(), _focus = new(),
        _schedule = new(), _interval = new(), _idle = new(),
        _clip = new(), _usb = new(), _power = new(), _session = new(), _net = new(),
        _setting = new(), _wifiJoin = new(), _voice = new();

    // "Bir ayar değişince": son okunan durumlar (arka planda okunur, arayüz donmaz)
    Dictionary<string, string>? _lastSettings;
    bool _settingsBusy;
    readonly Dictionary<Guid, (int n, long t)> _presses = new();

    readonly StringBuilder _typed = new();
    HashSet<string>? _lastProcs;
    string _lastFg = "";
    readonly Dictionary<Guid, DateTime> _lastInterval = new();
    readonly Dictionary<Guid, string> _lastSchedule = new();
    readonly HashSet<Guid> _idleFired = new();
    int _tick;
    bool _suspended, _startupDone;

    public TriggerHost()
    {
        _ui = Dispatcher.CurrentDispatcher;
        _kbProc = KeyboardProc;
        _mouseProc = MouseProc;
        _fgProc = ForegroundProc;
        _src = new HwndSource(new HwndSourceParameters("MakroTriggers") { Width = 0, Height = 0, WindowStyle = 0 });
        _src.AddHook(WndProc);
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
        _chordTimer = new DispatcherTimer(DispatcherPriority.Send);
        _chordTimer.Tick += (_, _) =>
        {
            _chordTimer.Stop();
            if (_chords != null) Apply(_chords.Timeout());
        };
        _sessionHandler = (_, e) => _ui.BeginInvoke(() => OnSession(e.Reason));
        Microsoft.Win32.SystemEvents.SessionSwitch += _sessionHandler;
    }

    public event Action? ConflictsChanged;

    // ---------------- Kurulum ----------------

    public void Rebuild()
    {
        Clear();
        if (Store.ReadOnly) return; // görüntü alma modu: sisteme hiçbir dinleyici kurma
        if (_suspended || Store.Settings.PauseAll) { ConflictsChanged?.Invoke(); return; }

        var active = Store.Macros.Where(m => m.Enabled && m.Trigger != null && m.Actions.Count > 0).ToList();
        List<Macro> Of(string kind) => active.Where(m => m.Trigger!.Kind == kind).ToList();

        // Tuşlar: "Ctrl + Alt + P" gibi klasik kısayollar Windows'a kaydedilir (en güvenilir yol).
        // Tek harf, "A + E" gibi aynı anda basılanlar ya da "normal işini de yapsın" seçilenler
        // klavye dinleyicisiyle yakalanır. Windows'a kaydedilemeyen kısayol da dinleyiciye düşer.
        var chords = new List<ChordMatcher.Chord>();
        foreach (var g in Of("hotkey").GroupBy(m =>
                     string.Join("+", InputSim.ParseKeys(m.Trigger!.Get("keys")).OrderBy(k => k)) + (m.Trigger.GetBool("pass") ? "|p" : "")))
        {
            var keys = InputSim.ParseKeys(g.First().Trigger!.Get("keys"));
            var main = InputSim.MainKeyCount(keys);
            if (main == 0) continue;
            var pass = g.First().Trigger!.GetBool("pass");
            if (!pass && main == 1 && keys.Count > 1)
            {
                var (mods, vk) = InputSim.ParseHotkey(g.First().Trigger!.Get("keys"));
                var id = _nextId++;
                if (vk != 0 && RegisterHotKey(_src.Handle, id, mods | MOD_NOREPEAT, (uint)vk)) { _hotkeys[id] = g.ToList(); continue; }
            }
            chords.Add(new ChordMatcher.Chord { Keys = keys.ToHashSet(), Tag = g.ToList(), PassThrough = pass });
        }
        if (chords.Count > 0)
            _chords = new ChordMatcher(chords, tag => ((List<Macro>)tag).Any(m => m.Enabled && Engine.QuickConditionsMet(m)));

        _text = Of("textShortcut").Where(m => m.Trigger!.Get("text").Length > 0).ToList();
        _mouse = Of("mouseButton");
        _appStart = Of("appStart");
        _appClose = Of("appClose");
        _focus = Of("windowFocus");
        _schedule = Of("schedule");
        _interval = Of("interval");
        _idle = Of("idle");
        _clip = Of("clipboardChange");
        _usb = Of("usbDrive");
        _power = Of("power");
        _session = Of("lockScreen");
        _net = Of("network");
        _setting = Of("settingChanged");
        _wifiJoin = Of("wifiJoin");
        _voice = Of("voice").Where(m => m.Trigger!.Get("phrase").Trim().Length > 0).ToList();
        _lastSettings = null;
        foreach (var m in Of("fileChange")) Watch(m);
        // Sesli komutlar: ayar açıksa ve en az bir sesli komut varsa mikrofon dinlenir; yoksa hiç dokunulmaz
        Voice.Configure(Store.Settings.VoiceEnabled ? _voice.Select(m => m.Trigger!.Get("phrase")).ToList() : new List<string>());
        if (_clip.Count > 0) _clipListening = AddClipboardFormatListener(_src.Handle);

        var hMod = GetModuleHandle(null);
        if (_text.Count > 0 || _chords != null) _kbHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, hMod, 0);
        if (_mouse.Count > 0 || _text.Count > 0) _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, hMod, 0);
        if (_focus.Count > 0 || _text.Count > 0)
            _fgHook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _fgProc, 0, 0, WINEVENT_OUTOFCONTEXT);

        foreach (var m in _interval) if (!_lastInterval.ContainsKey(m.Id)) _lastInterval[m.Id] = DateTime.Now;
        _lastProcs = null;
        _timer.Start();

        if (!_startupDone)
        {
            _startupDone = true;
            var startup = Of("startup");
            if (startup.Count > 0)
            {
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                t.Tick += (_, _) => { t.Stop(); foreach (var m in startup) Engine.Fire(m, new FireContext()); };
                t.Start();
            }
        }
        ConflictsChanged?.Invoke();
    }

    void Clear()
    {
        foreach (var id in _hotkeys.Keys) UnregisterHotKey(_src.Handle, id);
        _hotkeys.Clear();
        Conflicts.Clear();
        if (_kbHook != IntPtr.Zero) { UnhookWindowsHookEx(_kbHook); _kbHook = IntPtr.Zero; }
        if (_mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
        if (_fgHook != IntPtr.Zero) { UnhookWinEvent(_fgHook); _fgHook = IntPtr.Zero; }
        if (_chords != null)
        {
            _chordTimer.Stop();
            InputSim.SendRaw(_chords.Reset()); // tutulan harf kaybolmasın
            _chords = null;
        }
        if (_clipListening) { RemoveClipboardFormatListener(_src.Handle); _clipListening = false; }
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        _timer.Stop();
        _typed.Clear();
        Voice.Configure(new List<string>());
    }

    /// <summary>Kısayol kaydederken kendi kısayollarımız araya girmesin.</summary>
    public void Suspend() { _suspended = true; Clear(); }
    public void Resume() { _suspended = false; Rebuild(); }

    public void Dispose()
    {
        Clear();
        Microsoft.Win32.SystemEvents.SessionSwitch -= _sessionHandler;
        _src.Dispose();
    }

    void Fire(Macro m, FireContext? ctx = null)
    {
        // "İki / üç kez art arda basınca": basışlar yarım saniye içinde gelmeli
        if (m.Trigger?.Kind == "hotkey" && m.Trigger.GetInt("presses", 1) is var need and > 1)
        {
            var now = Environment.TickCount64;
            var n = _presses.TryGetValue(m.Id, out var p) && now - p.t <= 450 ? p.n + 1 : 1;
            if (n < need) { _presses[m.Id] = (n, now); return; }
            _presses.Remove(m.Id);
        }
        _ui.BeginInvoke(() => Engine.Fire(m, ctx ?? new FireContext()));
    }

    /// <summary>Ses tanıyıcı bir komut duydu (arka plan iş parçacığından gelir).</summary>
    public void OnVoice(string phrase)
    {
        _ui.BeginInvoke(() =>
        {
            foreach (var m in _voice)
                if (Voice.Normalize(m.Trigger!.Get("phrase")) == phrase) Fire(m, With("soz", "phrase", phrase));
        });
    }

    static FireContext With(string name, string alias, string value)
    {
        var ctx = new FireContext();
        ctx.Vars[name] = value;
        ctx.Vars[alias] = value;
        return ctx;
    }

    // ---------------- Kısayol tuşları ----------------

    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _hotkeys.TryGetValue(wParam.ToInt32(), out var list))
        {
            foreach (var m in list) Fire(m);
            handled = true;
        }
        else if (msg == 0x031D /*WM_CLIPBOARDUPDATE*/ && _clip.Count > 0 && !Engine.RecentlyWroteClipboard)
            _ui.BeginInvoke(OnClipboard, DispatcherPriority.Background);
        else if (msg == 0x0219 /*WM_DEVICECHANGE*/ && _usb.Count > 0 && wParam.ToInt64() is 0x8000 or 0x8004 && lParam != IntPtr.Zero)
        {
            // DEV_BROADCAST_VOLUME: tür 4. baytta (2 = birim), sürücü maskesi 12. baytta
            if (Marshal.ReadInt32(lParam, 4) == 2)
            {
                var mask = (uint)Marshal.ReadInt32(lParam, 12);
                var ev = wParam.ToInt64() == 0x8000 ? "in" : "out";
                for (var i = 0; i < 26; i++)
                {
                    if ((mask & (1u << i)) == 0) continue;
                    var drive = $"{(char)('A' + i)}:\\";
                    foreach (var m in _usb) if (m.Trigger!.Get("event", "in") == ev) Fire(m, With("surucu", "drive", drive));
                }
            }
        }
        return IntPtr.Zero;
    }

    void OnClipboard()
    {
        string text;
        try { text = System.Windows.Clipboard.ContainsText() ? System.Windows.Clipboard.GetText() : ""; }
        catch { return; } // pano başka uygulamada kilitli
        if (text.Length == 0) return;
        foreach (var m in _clip)
        {
            var filter = m.Trigger!.Get("contains");
            if (filter.Length == 0 || text.Contains(filter, StringComparison.CurrentCultureIgnoreCase)) Fire(m);
        }
    }

    void OnSession(Microsoft.Win32.SessionSwitchReason reason)
    {
        var ev = reason switch
        {
            Microsoft.Win32.SessionSwitchReason.SessionLock => "lock",
            Microsoft.Win32.SessionSwitchReason.SessionUnlock => "unlock",
            _ => "",
        };
        if (ev.Length == 0) return;
        foreach (var m in _session) if (m.Trigger!.Get("event", "unlock") == ev) Fire(m);
    }

    void Watch(Macro m)
    {
        var folder = Environment.ExpandEnvironmentVariables(m.Trigger!.Get("folder").Trim().Trim('"'));
        if (!Directory.Exists(folder)) { Store.Log($"{m.Name}: izlenecek klasör yok: {folder}"); return; }
        var filter = m.Trigger.Get("filter").Trim();
        var w = new FileSystemWatcher(folder, filter.Length == 0 ? "*" : filter)
        {
            IncludeSubdirectories = m.Trigger.GetBool("sub"),
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
        };
        var ev = m.Trigger.Get("event", "created");
        void On(string kind, string path)
        {
            if (ev != "any" && ev != kind) return;
            _ui.BeginInvoke(() =>
            {
                // Aynı dosya için art arda gelen olayları (kopyalama sırasında onlarca "değişti") tek sefere indir
                var key = m.Id + path;
                if (_fileSeen.TryGetValue(key, out var t) && (DateTime.Now - t).TotalSeconds < 2) return;
                _fileSeen[key] = DateTime.Now;
                if (_fileSeen.Count > 500) _fileSeen.Clear();
                Fire(m, With("dosya", "file", path));
            });
        }
        w.Created += (_, e) => On("created", e.FullPath);
        w.Renamed += (_, e) => On("created", e.FullPath); // tarayıcılar indirmeyi geçici addan yeniden adlandırır
        w.Changed += (_, e) => On("changed", e.FullPath);
        w.Deleted += (_, e) => On("deleted", e.FullPath);
        w.EnableRaisingEvents = true;
        _watchers.Add(w);
    }

    // ---------------- Yazılan kısaltmalar ----------------

    IntPtr KeyboardProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            try
            {
                var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                if (k.dwExtraInfo != MagicExtra)
                {
                    var msg = wParam.ToInt32();
                    var up = msg is 0x101 or 0x105; // WM_KEYUP, WM_SYSKEYUP
                    if (_chords != null)
                    {
                        var raw = new RawKey((int)k.vkCode, k.scanCode, (k.flags & 1) != 0, up);
                        var r = up ? _chords.KeyUp(raw) : _chords.KeyDown(raw);
                        Apply(r);
                        if (r.Swallow) return (IntPtr)1;
                    }
                    if (!up && _text.Count > 0) OnKey(k);
                }
            }
            catch (Exception ex) { Store.Log("Klavye dinleyicisi: " + ex.Message); /* hook asla çökmemeli */ }
        }
        return CallNextHookEx(_kbHook, nCode, wParam, lParam);
    }

    /// <summary>Tuş eşleştiricinin kararını uygula: tutulan tuşları geri gönder, makroları başlat.</summary>
    void Apply(ChordMatcher.Result r)
    {
        if (r.Replay.Count > 0)
        {
            InputSim.SendRaw(r.Replay);
            if (_text.Count > 0)
                foreach (var k in r.Replay)
                    if (!k.Up) OnKey(new KBDLLHOOKSTRUCT { vkCode = (uint)k.Vk, scanCode = k.Scan });
        }
        foreach (var tag in r.Fired)
            foreach (var m in (List<Macro>)tag) Fire(m);

        _chordTimer.Stop();
        if (_chords is { HasPending: true })
        {
            _chordTimer.Interval = TimeSpan.FromMilliseconds(_chords.WindowMs);
            _chordTimer.Start();
        }
    }

    void OnKey(KBDLLHOOKSTRUCT k)
    {
        var vk = (int)k.vkCode;
        if (vk == InputSim.VK_BACK) { if (_typed.Length > 0) _typed.Length--; return; }
        if (InputSim.IsModifier(vk) || vk == 0x14) return;
        if (vk is 0x0D or 0x09 or 0x1B or >= 0x21 and <= 0x28 or 0x2E) { _typed.Clear(); return; }

        var ctrl = IsDown(InputSim.VK_CONTROL);
        var altGr = IsDown(0xA5) && ctrl;
        if ((ctrl || IsDown(InputSim.VK_MENU) || IsDown(InputSim.VK_LWIN)) && !altGr) { _typed.Clear(); return; }

        var state = new byte[256];
        if (IsDown(InputSim.VK_SHIFT)) state[InputSim.VK_SHIFT] = 0x80;
        if ((GetKeyState(0x14) & 1) != 0) state[0x14] = 0x01;
        if (altGr) { state[InputSim.VK_CONTROL] = 0x80; state[InputSim.VK_MENU] = 0x80; state[0xA5] = 0x80; }

        var thread = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        var sb = new StringBuilder(8);
        // 0x4: klavye durumunu değiştirme (ölü tuşları bozmaz)
        var n = ToUnicodeEx((uint)vk, k.scanCode, state, sb, sb.Capacity, 0x4, GetKeyboardLayout(thread));
        if (n <= 0) return;

        _typed.Append(sb.ToString(0, n));
        if (_typed.Length > 64) _typed.Remove(0, _typed.Length - 64);
        var typed = _typed.ToString();

        foreach (var m in _text)
        {
            var t = m.Trigger!.Get("text");
            if (!typed.EndsWith(t, StringComparison.CurrentCultureIgnoreCase)) continue;
            _typed.Clear();
            Fire(m, new FireContext { EraseChars = m.Trigger.GetBool("erase", true) ? t.Length : 0 });
            break;
        }
    }

    // ---------------- Fare tuşları ----------------

    IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var msg = wParam.ToInt32();
            if (msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN) _typed.Clear();
            else if (msg is WM_MBUTTONDOWN or WM_XBUTTONDOWN && _mouse.Count > 0)
            {
                try
                {
                    var s = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                    if (s.dwExtraInfo != MagicExtra)
                    {
                        var btn = msg == WM_MBUTTONDOWN ? "middle" : (s.mouseData >> 16) == 1 ? "x1" : "x2";
                        var mod = IsDown(InputSim.VK_CONTROL) ? "ctrl" : IsDown(InputSim.VK_SHIFT) ? "shift" : IsDown(InputSim.VK_MENU) ? "alt" : "none";
                        foreach (var m in _mouse)
                            if (m.Trigger!.Get("button", "x1") == btn && m.Trigger.Get("mod", "none") == mod) Fire(m);
                    }
                }
                catch { }
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    // ---------------- Pencere değişimi ----------------

    void ForegroundProc(IntPtr hook, uint evt, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        _typed.Clear();
        if (_focus.Count == 0) return;
        var name = ProcessNameOf(hwnd);
        if (name.Length == 0 || name == _lastFg) return;
        _lastFg = name;
        foreach (var m in _focus) if (Engine.AppMatches(name, m.Trigger!.Get("app"))) Fire(m);
    }

    // ---------------- Zamanlayıcı: saat, aralık, boşta, uygulamalar ----------------

    void Tick()
    {
        _tick++;
        var now = DateTime.Now;

        foreach (var m in _schedule)
        {
            var key = now.ToString("yyyyMMddHHmm");
            if (now.ToString("HH:mm") == Engine.ParseTime(m.Trigger!.Get("time", "09:00")).ToString(@"hh\:mm")
                && m.Trigger.Get("days", "1234567").Contains(Engine.DayDigit(now))
                && (!_lastSchedule.TryGetValue(m.Id, out var last) || last != key))
            {
                _lastSchedule[m.Id] = key;
                Fire(m);
            }
        }

        foreach (var m in _interval)
        {
            var minutes = Math.Max(1, m.Trigger!.GetInt("minutes", 30));
            if (!_lastInterval.TryGetValue(m.Id, out var last)) { _lastInterval[m.Id] = now; continue; }
            if ((now - last).TotalMinutes >= minutes) { _lastInterval[m.Id] = now; Fire(m); }
        }

        if (_idle.Count > 0)
        {
            var idle = IdleTime();
            if (idle.TotalSeconds < 3) _idleFired.Clear();
            foreach (var m in _idle)
                if (idle.TotalMinutes >= Math.Max(1, m.Trigger!.GetInt("minutes", 10)) && _idleFired.Add(m.Id)) Fire(m);
        }

        if ((_appStart.Count > 0 || _appClose.Count > 0) && _tick % 2 == 0) ScanProcesses();
        if (_power.Count > 0 && _tick % 3 == 0) CheckPower();
        if (_net.Count > 0 && _tick % 3 == 0) CheckNetwork();
        if ((_setting.Count > 0 || _wifiJoin.Count > 0) && _tick % 2 == 0) CheckSettings();
    }

    void CheckSettings()
    {
        if (_settingsBusy) return;
        _settingsBusy = true;
        var wanted = _setting.Select(m => m.Trigger!.Get("what", "wifi")).ToHashSet();
        if (_wifiJoin.Count > 0) wanted.Add("ssid");
        System.Threading.Tasks.Task.Run(() =>
        {
            Dictionary<string, string> now;
            try { now = SystemCtl.Snapshot(wanted); }
            catch { now = new Dictionary<string, string>(); }
            _ui.BeginInvoke(() =>
            {
                _settingsBusy = false;
                var last = _lastSettings;
                _lastSettings = now;
                if (last == null) return; // ilk okuma: sadece hatırla
                foreach (var m in _setting)
                {
                    var what = m.Trigger!.Get("what", "wifi");
                    if (!now.TryGetValue(what, out var v) || !last.TryGetValue(what, out var old) || v == old) continue;
                    var to = m.Trigger.Get("to", "off");
                    if (to == "any" || to == v) Fire(m);
                }
                if (now.TryGetValue("ssid", out var ssid) && last.TryGetValue("ssid", out var oldSsid) && ssid != oldSsid)
                    foreach (var m in _wifiJoin)
                    {
                        var name = m.Trigger!.Get("name").Trim();
                        var joined = m.Trigger.Get("event", "in") == "in";
                        var net = joined ? ssid : oldSsid;
                        if (net.Length == 0) continue;
                        if (name.Length == 0 || string.Equals(name, net, StringComparison.CurrentCultureIgnoreCase))
                            Fire(m, With("ag", "network", net));
                    }
            });
        });
    }

    void CheckPower()
    {
        var ps = System.Windows.Forms.SystemInformation.PowerStatus;
        var online = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
        var hasBattery = !ps.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery)
                         && ps.BatteryLifePercent is >= 0 and <= 1;
        var pct = (int)Math.Round(ps.BatteryLifePercent * 100);
        foreach (var m in _power)
        {
            switch (m.Trigger!.Get("event", "unplug"))
            {
                case "plug": if (_lastOnline == false && online) Fire(m); break;
                case "unplug": if (_lastOnline == true && !online) Fire(m); break;
                case "low":
                    var limit = Math.Clamp(m.Trigger.GetInt("percent", 20), 1, 99);
                    if (!hasBattery || online || pct > limit) _lowFired.Remove(m.Id);
                    else if (_lowFired.Add(m.Id)) Fire(m);
                    break;
            }
        }
        _lastOnline = online;
    }

    void CheckNetwork()
    {
        bool up;
        try { up = NetworkInterface.GetIsNetworkAvailable(); } catch { return; }
        if (_lastNet is { } last && last != up)
            foreach (var m in _net)
                if (m.Trigger!.Get("event", "up") == (up ? "up" : "down")) Fire(m);
        _lastNet = up;
    }

    void ScanProcesses()
    {
        var current = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { current.Add(p.ProcessName); } catch { }
            p.Dispose();
        }
        if (_lastProcs != null)
        {
            foreach (var m in _appStart)
            {
                var app = Engine.NormalizeApp(m.Trigger!.Get("app"));
                if (app.Length > 0 && current.Contains(app) && !_lastProcs.Contains(app)) Fire(m);
            }
            foreach (var m in _appClose)
            {
                var app = Engine.NormalizeApp(m.Trigger!.Get("app"));
                if (app.Length > 0 && !current.Contains(app) && _lastProcs.Contains(app)) Fire(m);
            }
        }
        _lastProcs = current;
    }
}
