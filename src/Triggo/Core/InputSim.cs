using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Input;
using Triggo.Native;
using static Triggo.Native.Win32;

namespace Triggo.Core;

/// <summary>Klavye ve fare taklidi (SendInput) + tuş adlarını çözümleme.</summary>
public static class InputSim
{
    public const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C, VK_RETURN = 0x0D, VK_BACK = 0x08, VK_TAB = 0x09;

    static readonly Dictionary<string, int> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Ctrl"] = VK_CONTROL, ["Control"] = VK_CONTROL, ["Alt"] = VK_MENU, ["Shift"] = VK_SHIFT, ["Win"] = VK_LWIN,
        ["Enter"] = 0x0D, ["Return"] = 0x0D, ["Esc"] = 0x1B, ["Escape"] = 0x1B, ["Space"] = 0x20, ["Tab"] = 0x09,
        ["Backspace"] = 0x08, ["Delete"] = 0x2E, ["Del"] = 0x2E, ["Insert"] = 0x2D, ["Home"] = 0x24, ["End"] = 0x23,
        ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["Up"] = 0x26, ["Down"] = 0x28, ["Left"] = 0x25, ["Right"] = 0x27,
        ["PrintScreen"] = 0x2C, ["Pause"] = 0x13, ["CapsLock"] = 0x14, ["NumLock"] = 0x90, ["ScrollLock"] = 0x91, ["Menu"] = 0x5D,
        ["VolumeUp"] = 0xAF, ["VolumeDown"] = 0xAE, ["VolumeMute"] = 0xAD,
        ["MediaNext"] = 0xB0, ["MediaPrev"] = 0xB1, ["MediaStop"] = 0xB2, ["MediaPlayPause"] = 0xB3,
        ["Num*"] = 0x6A, ["Num+"] = 0x6B, ["Num-"] = 0x6D, ["Num."] = 0x6E, ["Num/"] = 0x6F,
    };

    static readonly HashSet<int> Extended = new() { 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x2D, 0x2E, 0x5B, 0x5C, 0x5D, 0x6F, 0x90, 0x2C, 0xA3, 0xA5,
        0xAD, 0xAE, 0xAF, 0xB0, 0xB1, 0xB2, 0xB3 };

    // ---------- Tuş adı <-> sanal tuş kodu ----------

    public static int ParseKey(string token)
    {
        token = token.Trim();
        if (token.Length == 0) return 0;
        if (Named.TryGetValue(token, out var vk)) return vk;
        if (token.Length > 1 && (token[0] == 'F' || token[0] == 'f') && int.TryParse(token[1..], out var fn) && fn is >= 1 and <= 24) return 0x70 + fn - 1;
        if (token.StartsWith("Num", StringComparison.OrdinalIgnoreCase) && token.Length == 4 && char.IsDigit(token[3])) return 0x60 + (token[3] - '0');
        if (token.Length == 1)
        {
            var c = token[0];
            if (c is >= 'a' and <= 'z') c = char.ToUpperInvariant(c);
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9') return c;
            var scan = VkKeyScanEx(c, GetKeyboardLayout(0));
            if (scan != -1) return scan & 0xFF;
        }
        if (Enum.TryParse<Key>(token, true, out var k)) return KeyInterop.VirtualKeyFromKey(k);
        return 0;
    }

    public static string KeyName(Key k)
    {
        switch (k)
        {
            case Key.LeftCtrl: case Key.RightCtrl: return "Ctrl";
            case Key.LeftAlt: case Key.RightAlt: return "Alt";
            case Key.LeftShift: case Key.RightShift: return "Shift";
            case Key.LWin: case Key.RWin: return "Win";
            case Key.Return: return "Enter";
            case Key.Escape: return "Esc";
            case Key.Back: return "Backspace";
            case Key.Prior: return "PageUp";
            case Key.Next: return "PageDown";
            case Key.Snapshot: return "PrintScreen";
            case Key.Capital: return "CapsLock";
            case Key.Apps: return "Menu";
            case Key.MediaPlayPause: return "MediaPlayPause";
            case Key.MediaNextTrack: return "MediaNext";
            case Key.MediaPreviousTrack: return "MediaPrev";
        }
        if (k is >= Key.A and <= Key.Z) return k.ToString();
        if (k is >= Key.D0 and <= Key.D9) return ((char)('0' + (k - Key.D0))).ToString();
        if (k is >= Key.NumPad0 and <= Key.NumPad9) return "Num" + (k - Key.NumPad0);
        if (k is >= Key.F1 and <= Key.F24) return k.ToString();
        var vk = KeyInterop.VirtualKeyFromKey(k);
        if (vk >= 0xBA && vk <= 0xE2) // Oem tuşları: klavyedeki karakteri göster
        {
            var ch = (char)(MapVirtualKey((uint)vk, 2) & 0xFFFF);
            if (ch != 0) return ch.ToString();
        }
        return k.ToString();
    }

    public static bool IsModifier(int vk) => vk is VK_CONTROL or VK_MENU or VK_SHIFT or VK_LWIN or VK_RWIN or 0xA0 or 0xA1 or 0xA2 or 0xA3 or 0xA4 or 0xA5;

    /// <summary>"Ctrl + Alt + P" → (RegisterHotKey modları, tuş)</summary>
    public static (uint mods, int vk) ParseHotkey(string combo)
    {
        uint mods = 0; int key = 0;
        foreach (var t in Tokens(combo))
        {
            var vk = ParseKey(t);
            switch (vk)
            {
                case VK_CONTROL: mods |= MOD_CONTROL; break;
                case VK_MENU: mods |= MOD_ALT; break;
                case VK_SHIFT: mods |= MOD_SHIFT; break;
                case VK_LWIN: mods |= MOD_WIN; break;
                default: key = vk; break;
            }
        }
        return (mods, key);
    }

    /// <summary>"A + E", "Ctrl + Shift + K", "F9" → tuş kodları (tekrarsız, sırası korunur). Anlaşılmayan tuş varsa boş.</summary>
    public static List<int> ParseKeys(string combo)
    {
        var list = new List<int>();
        foreach (var t in Tokens(combo))
        {
            var vk = ChordMatcher.Norm(ParseKey(t));
            if (vk == 0) return new List<int>();
            if (!list.Contains(vk)) list.Add(vk);
        }
        return list;
    }

    /// <summary>Ctrl/Alt/Shift/Win dışındaki tuş sayısı.</summary>
    public static int MainKeyCount(IEnumerable<int> vks) => vks.Count(v => !IsModifier(v));

    static IEnumerable<string> Tokens(string combo)
    {
        // "+" tuşunun kendisi de yazılabilsin: "Ctrl + +" gibi
        var parts = combo.Split(new[] { " + " }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).ToList();
        if (parts.Count == 1 && parts[0].Contains('+') && parts[0].Length > 1)
            parts = parts[0].Split('+', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).ToList();
        return parts.Where(p => p.Length > 0);
    }

    // ---------- Klavye ----------

    static INPUT KeyInput(int vk, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT {
            wVk = (ushort)vk, wScan = (ushort)MapVirtualKey((uint)vk, 0),
            dwFlags = (up ? KEYEVENTF_KEYUP : 0) | (Extended.Contains(vk) ? KEYEVENTF_EXTENDEDKEY : 0),
            dwExtraInfo = MagicExtra } }
    };

    static INPUT Unicode(char c, bool up) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = 0, wScan = c, dwFlags = KEYEVENTF_UNICODE | (up ? KEYEVENTF_KEYUP : 0), dwExtraInfo = MagicExtra } }
    };

    static void Send(params INPUT[] inputs) => SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());

    public static void Tap(int vk) => Send(KeyInput(vk, false), KeyInput(vk, true));
    public static void KeyDown(int vk) => Send(KeyInput(vk, false));
    public static void KeyUp(int vk) => Send(KeyInput(vk, true));

    /// <summary>Hook'un tuttuğu gerçek tuş olayını aynen (tarama kodu ve genişletilmiş bayrağıyla) geri gönderir.</summary>
    public static void SendRaw(IEnumerable<RawKey> keys)
    {
        var list = keys.Select(k => new INPUT
        {
            type = INPUT_KEYBOARD,
            U = new InputUnion { ki = new KEYBDINPUT {
                wVk = (ushort)k.Vk, wScan = (ushort)k.Scan,
                dwFlags = (k.Up ? KEYEVENTF_KEYUP : 0) | (k.Extended ? KEYEVENTF_EXTENDEDKEY : 0),
                dwExtraInfo = MagicExtra } }
        }).ToArray();
        if (list.Length > 0) Send(list);
    }

    /// <summary>"Ctrl + C" ya da birden çok: "Ctrl + C, Ctrl + V"</summary>
    public static void PressCombo(string combos)
    {
        foreach (var combo in combos.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            var vks = Tokens(combo).Select(ParseKey).Where(v => v != 0).ToList();
            if (vks.Count == 0) throw new ArgumentException(Loc.F("Tuş anlaşılamadı: {0}", "Unknown key: {0}", combo));
            var list = new List<INPUT>();
            foreach (var v in vks) list.Add(KeyInput(v, false));
            foreach (var v in Enumerable.Reverse(vks)) list.Add(KeyInput(v, true));
            Send(list.ToArray());
            Thread.Sleep(40);
        }
    }

    public static void TypeText(string text, int delayMs)
    {
        text = text.Replace("\r\n", "\n");
        foreach (var c in text)
        {
            if (c == '\n') Tap(VK_RETURN);
            else if (c == '\t') Tap(VK_TAB);
            else Send(Unicode(c, false), Unicode(c, true));
            if (delayMs > 0) Thread.Sleep(delayMs);
        }
    }

    public static void Backspace(int count)
    {
        for (var i = 0; i < count; i++) { Tap(VK_BACK); Thread.Sleep(2); }
    }

    /// <summary>Kısayol tuşları hâlâ basılıyken yazarsak Ctrl+harf olur; bırakılmasını bekle.</summary>
    public static void WaitModifiersReleased(int timeoutMs = 2500)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            if (!IsDown(VK_CONTROL) && !IsDown(VK_MENU) && !IsDown(VK_SHIFT) && !IsDown(VK_LWIN) && !IsDown(VK_RWIN)) return;
            Thread.Sleep(15);
        }
        // Hâlâ basılı görünüyorsa (takılı tuş) bırak
        foreach (var vk in new[] { VK_CONTROL, VK_MENU, VK_SHIFT, VK_LWIN })
            if (IsDown(vk)) Send(KeyInput(vk, true));
    }

    // ---------- Fare ----------

    public static void Click(int x, int y, string how, bool moveBack)
    {
        GetCursorPos(out var old);
        SetCursorPos(x, y);
        Thread.Sleep(30);
        (uint down, uint up) = how switch
        {
            "right" => (MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP),
            "middle" => (MOUSEEVENTF_MIDDLEDOWN, MOUSEEVENTF_MIDDLEUP),
            _ => (MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP),
        };
        var times = how == "double" ? 2 : 1;
        for (var i = 0; i < times; i++)
        {
            Send(Mouse(down), Mouse(up));
            if (times > 1) Thread.Sleep(60);
        }
        if (moveBack) { Thread.Sleep(30); SetCursorPos(old.X, old.Y); }
    }

    public static void MoveTo(int x, int y) => SetCursorPos(x, y);

    public static (int x, int y) CursorPos() { GetCursorPos(out var p); return (p.X, p.Y); }

    /// <summary>Sol tuşu basılı tutarak A noktasından B noktasına sürükler.</summary>
    public static void Drag(int x1, int y1, int x2, int y2, int durationMs)
    {
        SetCursorPos(x1, y1);
        Thread.Sleep(40);
        Send(Mouse(MOUSEEVENTF_LEFTDOWN));
        try
        {
            var steps = Math.Clamp(durationMs / 15, 5, 400);
            for (var i = 1; i <= steps; i++)
            {
                SetCursorPos(x1 + (x2 - x1) * i / steps, y1 + (y2 - y1) * i / steps);
                Thread.Sleep(Math.Max(1, durationMs / steps));
            }
            Thread.Sleep(40);
        }
        finally { Send(Mouse(MOUSEEVENTF_LEFTUP)); }
    }

    public static void MouseButton(string button, bool up)
    {
        var flag = (button, up) switch
        {
            ("right", false) => MOUSEEVENTF_RIGHTDOWN, ("right", true) => MOUSEEVENTF_RIGHTUP,
            ("middle", false) => MOUSEEVENTF_MIDDLEDOWN, ("middle", true) => MOUSEEVENTF_MIDDLEUP,
            (_, false) => MOUSEEVENTF_LEFTDOWN, _ => MOUSEEVENTF_LEFTUP,
        };
        Send(Mouse(flag));
    }

    /// <summary>Fare tekerleği: pozitif yukarı, negatif aşağı (çentik sayısı).</summary>
    public static void Scroll(int notches)
    {
        var step = Math.Sign(notches);
        for (var i = 0; i < Math.Abs(notches); i++)
        {
            Send(Mouse(MOUSEEVENTF_WHEEL, unchecked((uint)(step * 120))));
            Thread.Sleep(25);
        }
    }

    static INPUT Mouse(uint flags, uint data = 0) => new()
    {
        type = INPUT_MOUSE,
        U = new InputUnion { mi = new MOUSEINPUT { dwFlags = flags, mouseData = data, dwExtraInfo = MagicExtra } }
    };

    public static (int x, int y) ParsePoint(string s)
    {
        var p = s.Split(',', ';', ' ').Where(t => t.Length > 0).ToArray();
        if (p.Length >= 2 && int.TryParse(p[0], out var x) && int.TryParse(p[1], out var y)) return (x, y);
        throw new ArgumentException(Loc.S("Geçersiz konum", "Invalid position"));
    }
}
