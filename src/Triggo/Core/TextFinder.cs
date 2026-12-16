using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Triggo.Native;

namespace Triggo.Core;

/// <summary>
/// "Yazıya dokun": önce uygulamanın erişilebilirlik ağacında (UI Automation) arar,
/// bulamazsa ekranın görüntüsünü Windows OCR ile okuyup yazının yerine tıklar.
/// </summary>
public static class TextFinder
{
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);

    public static void ClickText(string text, string app, double waitSec, string method, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException(Loc.S("Aranacak yazı boş", "Text to find is empty"));
        var until = DateTime.Now.AddSeconds(Math.Max(0.5, waitSec));
        var useUia = method != "ocr";
        var useOcr = method != "uia";
        var focused = false;

        do
        {
            ct.ThrowIfCancellationRequested();
            var hwnd = WindowOf(app);
            if (!string.IsNullOrWhiteSpace(app) && hwnd != IntPtr.Zero && !focused)
            {
                Win32.ForceForeground(hwnd);
                focused = true;
                Thread.Sleep(250);
            }

            if (useUia && hwnd != IntPtr.Zero)
            {
                try
                {
                    var el = FindElement(AutomationElement.FromHandle(hwnd), text);
                    if (el != null && Activate(el, hwnd)) return;
                }
                catch (ElementNotAvailableException) { }
                catch (COMException) { }
            }

            if (useOcr)
            {
                var r = OcrFind(text, hwnd).GetAwaiter().GetResult();
                if (r is { } rect)
                {
                    InputSim.WaitModifiersReleased();
                    InputSim.Click(rect.X + rect.Width / 2, rect.Y + rect.Height / 2, "left", false);
                    return;
                }
            }

            Thread.Sleep(350);
        } while (DateTime.Now < until);

        throw new InvalidOperationException(Loc.F("“{0}” yazısı ekranda bulunamadı", "Text “{0}” was not found", text));
    }

    /// <summary>Yazı şu an görünüyor mu? (tıklamaz, beklemez)</summary>
    public static bool IsVisible(string text, string app, string method = "smart")
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var hwnd = WindowOf(app);
        if (!string.IsNullOrWhiteSpace(app) && hwnd == IntPtr.Zero) return false;
        if (method != "ocr" && hwnd != IntPtr.Zero)
        {
            try { if (FindElement(AutomationElement.FromHandle(hwnd), text) != null) return true; }
            catch (ElementNotAvailableException) { }
            catch (COMException) { }
        }
        return method != "uia" && OcrFind(text, hwnd).GetAwaiter().GetResult() != null;
    }

    /// <summary>Boşsa öndeki pencere; değilse o uygulamanın ana penceresi.</summary>
    public static IntPtr WindowOf(string app)
    {
        if (string.IsNullOrWhiteSpace(app)) return Win32.GetForegroundWindow();
        foreach (var p in Process.GetProcessesByName(Engine.NormalizeApp(app)))
        {
            using (p)
            {
                try { if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle; } catch { }
            }
        }
        return IntPtr.Zero;
    }

    // ---------------- UI Automation ----------------

    static AutomationElement? FindElement(AutomationElement root, string text)
    {
        var visible = new PropertyCondition(AutomationElement.IsOffscreenProperty, false);
        var exact = new AndCondition(new PropertyCondition(AutomationElement.NameProperty, text, PropertyConditionFlags.IgnoreCase), visible);
        var hit = root.FindFirst(TreeScope.Descendants, exact);
        if (hit != null) return hit;

        // İçeren en kısa adı seç ("Gönder" → "Gönder (Ctrl+Enter)")
        AutomationElement? best = null;
        var bestLen = int.MaxValue;
        var all = root.FindAll(TreeScope.Descendants, visible);
        var limit = Math.Min(all.Count, 6000);
        for (var i = 0; i < limit; i++)
        {
            string name;
            try { name = all[i].Current.Name; } catch { continue; }
            if (!string.IsNullOrEmpty(name) && name.Length < bestLen && name.Contains(text, StringComparison.CurrentCultureIgnoreCase))
            {
                best = all[i];
                bestLen = name.Length;
            }
        }
        return best;
    }

    static bool Activate(AutomationElement el, IntPtr hwnd)
    {
        // Görünürse gerçek bir tıklama yap: en "insan gibi" ve en uyumlu yöntem
        var r = el.Current.BoundingRectangle;
        if (!r.IsEmpty && r.Width > 0 && r.Height > 0 && !double.IsInfinity(r.X))
        {
            if (Win32.GetForegroundWindow() != hwnd) { Win32.ForceForeground(hwnd); Thread.Sleep(150); }
            InputSim.WaitModifiersReleased();
            InputSim.Click((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2), "left", false);
            return true;
        }
        if (el.TryGetCurrentPattern(InvokePattern.Pattern, out var ip)) { ((InvokePattern)ip).Invoke(); return true; }
        if (el.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var sp)) { ((SelectionItemPattern)sp).Select(); return true; }
        if (el.TryGetCurrentPattern(TogglePattern.Pattern, out var tp)) { ((TogglePattern)tp).Toggle(); return true; }
        if (el.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var ep)) { ((ExpandCollapsePattern)ep).Expand(); return true; }
        return false;
    }

    /// <summary>Ekranda imlecin altındaki öğe (seçici için): ad ve uygulama.</summary>
    public static (string name, string app) ElementAt(int x, int y)
    {
        try
        {
            var el = AutomationElement.FromPoint(new System.Windows.Point(x, y));
            var name = el.Current.Name ?? "";
            var app = "";
            try { using var p = Process.GetProcessById(el.Current.ProcessId); app = p.ProcessName; } catch { }
            return (name.Trim(), app);
        }
        catch { return ("", ""); }
    }

    // ---------------- OCR ----------------

    static async Task<Rectangle?> OcrFind(string text, IntPtr hwnd)
    {
        Rectangle bounds;
        if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out var wr) && wr.Right - wr.Left > 20)
            bounds = Rectangle.FromLTRB(wr.Left, wr.Top, wr.Right, wr.Bottom);
        else
            bounds = System.Windows.Forms.SystemInformation.VirtualScreen;
        bounds.Intersect(System.Windows.Forms.SystemInformation.VirtualScreen);
        if (bounds.Width < 10 || bounds.Height < 10) return null;

        var engine = global::Windows.Media.Ocr.OcrEngine.TryCreateFromUserProfileLanguages()
                     ?? global::Windows.Media.Ocr.OcrEngine.TryCreateFromLanguage(new global::Windows.Globalization.Language("en-US"));
        if (engine == null) return null;

        // OCR'nin boyut sınırı var: gerekirse küçült, sonra koordinatları geri ölçekle
        var max = (double)global::Windows.Media.Ocr.OcrEngine.MaxImageDimension;
        var scale = Math.Min(1.0, max / Math.Max(bounds.Width, bounds.Height));

        using var shot = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(bounds.Left, bounds.Top, 0, 0, bounds.Size);

        Bitmap img = shot;
        if (scale < 1.0)
        {
            img = new Bitmap(shot, (int)(bounds.Width * scale), (int)(bounds.Height * scale));
        }

        try
        {
            using var ms = new MemoryStream();
            img.Save(ms, ImageFormat.Bmp);
            ms.Position = 0;
            using var ras = ms.AsRandomAccessStream();
            var decoder = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(ras);
            using var sb = await decoder.GetSoftwareBitmapAsync(
                global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
                global::Windows.Graphics.Imaging.BitmapAlphaMode.Premultiplied);
            var result = await engine.RecognizeAsync(sb);

            foreach (var line in result.Lines)
            {
                var words = line.Words.ToList();
                if (words.Count == 0) continue;
                var starts = new List<int>();
                var joined = "";
                foreach (var w in words)
                {
                    if (joined.Length > 0) joined += " ";
                    starts.Add(joined.Length);
                    joined += w.Text;
                }
                var idx = joined.IndexOf(text, StringComparison.CurrentCultureIgnoreCase);
                if (idx < 0) continue;
                var end = idx + text.Length;

                double l = double.MaxValue, t = double.MaxValue, rr = 0, b = 0;
                for (var i = 0; i < words.Count; i++)
                {
                    var ws = starts[i];
                    var we = ws + words[i].Text.Length;
                    if (we <= idx || ws >= end) continue;
                    var br = words[i].BoundingRect;
                    l = Math.Min(l, br.X); t = Math.Min(t, br.Y);
                    rr = Math.Max(rr, br.X + br.Width); b = Math.Max(b, br.Y + br.Height);
                }
                if (rr <= 0) continue;
                return new Rectangle(
                    bounds.Left + (int)(l / scale), bounds.Top + (int)(t / scale),
                    (int)((rr - l) / scale), (int)((b - t) / scale));
            }
            return null;
        }
        finally
        {
            if (!ReferenceEquals(img, shot)) img.Dispose();
        }
    }
}
