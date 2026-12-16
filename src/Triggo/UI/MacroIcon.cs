using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Triggo.Core;

namespace Triggo.UI;

/// <summary>Kısayollar için makroya özel simge (.ico): renkli yuvarlak kare + makronun ilk eyleminin simgesi.</summary>
public static class MacroIcon
{
    static string Dir => Path.Combine(Store.Dir, "icons");

    static readonly (Color a, Color b)[] Gradients =
    {
        (Color.FromRgb(0x7C, 0x5C, 0xFF), Color.FromRgb(0x4F, 0x8C, 0xFF)),
        (Color.FromRgb(0xFF, 0x6B, 0x8B), Color.FromRgb(0xFF, 0x9F, 0x5A)),
        (Color.FromRgb(0x22, 0xC5, 0x8B), Color.FromRgb(0x1E, 0xA7, 0xD8)),
        (Color.FromRgb(0xF5, 0xA6, 0x23), Color.FromRgb(0xF0, 0x5A, 0x5A)),
        (Color.FromRgb(0x8E, 0x5B, 0xFF), Color.FromRgb(0xE0, 0x56, 0xC8)),
        (Color.FromRgb(0x2D, 0x9C, 0xDB), Color.FromRgb(0x56, 0xCC, 0xF2)),
    };

    /// <summary>Simgeyi gerekirse üretir ve yolunu döndürür (arayüz iş parçacığında çağrılmalı).</summary>
    public static string Ensure(Macro m)
    {
        var glyph = Catalog.Get(m.Actions.FirstOrDefault()?.Kind ?? "")?.Icon ?? "";
        var colors = Gradients[(int)((uint)m.Id.GetHashCode() % Gradients.Length)];
        var key = $"{(int)glyph[0]:x4}{colors.a.R:x2}";
        Directory.CreateDirectory(Dir);
        var file = Path.Combine(Dir, $"{m.Id:N}-{key}.ico");
        if (File.Exists(file)) return file;
        foreach (var old in Directory.EnumerateFiles(Dir, $"{m.Id:N}-*.ico")) try { File.Delete(old); } catch { }

        var sizes = new[] { 256, 64, 48, 32, 16 };
        var pngs = sizes.Select(s => Render(s, glyph, colors.a, colors.b)).ToList();
        using var fs = File.Create(file);
        using var w = new BinaryWriter(fs);
        // ICO başlığı + PNG sıkıştırılmış girişler (Windows Vista ve sonrası)
        w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
        var offset = 6 + 16 * sizes.Length;
        for (var i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32);
            w.Write(pngs[i].Length);
            w.Write(offset);
            offset += pngs[i].Length;
        }
        foreach (var p in pngs) w.Write(p);
        return file;
    }

    static byte[] Render(int size, string glyph, Color a, Color b)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var r = size * 0.22;
            var brush = new LinearGradientBrush(a, b, 45);
            dc.DrawRoundedRectangle(brush, null, new Rect(0, 0, size, size), r, r);
            var ft = new FormattedText(glyph, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                size * 0.5, Brushes.White, 1.0);
            dc.DrawText(ft, new Point((size - ft.Width) / 2, (size - ft.Height) / 2));
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>Artık kullanılmayan simgeleri siler.</summary>
    public static void Clean(IEnumerable<Guid> keep)
    {
        if (!Directory.Exists(Dir)) return;
        var ids = keep.Select(g => g.ToString("N")).ToHashSet();
        foreach (var f in Directory.EnumerateFiles(Dir, "*.ico"))
            if (!ids.Contains(Path.GetFileName(f).Split('-')[0])) try { File.Delete(f); } catch { }
    }
}
