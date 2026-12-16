using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.Json;

namespace Triggo.Core;

/// <summary>
/// "Kısayola tıklayınca" tetikleyicisi: masaüstüne / Başlat menüsüne makroyu çalıştıran simgeler koyar.
/// Sadece kendi oluşturduğu kısayollara dokunur (data\shortcuts.json'da kayıtlı olanlar);
/// aynı adda başka bir dosya varsa onun üzerine yazmaz.
/// </summary>
public static class Shortcuts
{
    static string ManifestFile => Path.Combine(Store.Dir, "shortcuts.json");
    public static string DesktopDir => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    public static string StartDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Triggo");

    /// <summary>Kısayolları makrolarla eşitler. iconFor: makronun .ico dosyası (yoksa exe simgesi kullanılır).</summary>
    public static void Sync(Func<Macro, string?> iconFor)
    {
        if (Store.ReadOnly || Environment.ProcessPath is not { } exe) return;
        var old = Load();
        var want = new Dictionary<string, (Macro m, string stamp, string? icon)>(StringComparer.OrdinalIgnoreCase);

        foreach (var m in Store.Macros.Where(m => m.Trigger?.Kind == "shortcut"))
        {
            var dirs = m.Trigger!.Get("place", "desktop") switch
            {
                "start" => new[] { StartDir },
                "both" => new[] { DesktopDir, StartDir },
                _ => new[] { DesktopDir },
            };
            string? icon = null;
            try { icon = iconFor(m); } catch (Exception ex) { Store.Log("Simge üretilemedi: " + ex.Message); }
            foreach (var dir in dirs)
            {
                var path = FreePath(dir, SafeName(m.Name), m.Id, old, want);
                want[path] = (m, $"{m.Id}|{exe}|{icon}|{m.Name}", icon);
            }
        }

        // Artık istenmeyen (makro silindi, adı ya da yeri değişti) kısayolları kaldır
        foreach (var path in old.Keys.Where(p => !want.ContainsKey(p)))
            try { if (File.Exists(path)) File.Delete(path); } catch { }

        var manifest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (path, (m, stamp, icon)) in want)
        {
            if (!File.Exists(path) || !old.TryGetValue(path, out var oldStamp) || oldStamp != stamp)
            {
                try { Create(path, exe, $"--run {m.Id}", m.Name, icon); }
                catch (Exception ex) { Store.Log($"Kısayol oluşturulamadı ({path}): {ex.Message}"); continue; }
            }
            manifest[path] = stamp;
        }
        Save(manifest);

        // Boş kalan Başlat menüsü klasörünü (ve eski "Makro" adıyla kalanı) kaldır
        foreach (var dir in new[] { StartDir, Path.Combine(Path.GetDirectoryName(StartDir)!, "Makro") })
            try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch { }
    }

    /// <summary>Bu makronun kısayollarının yolları.</summary>
    public static IEnumerable<string> PathsOf(Guid id) =>
        Load().Where(kv => kv.Value.StartsWith(id + "|", StringComparison.Ordinal)).Select(kv => kv.Key);

    static string FreePath(string dir, string name, Guid id, Dictionary<string, string> old,
                           Dictionary<string, (Macro m, string stamp, string? icon)> taken)
    {
        for (var i = 1; ; i++)
        {
            var path = Path.Combine(dir, (i == 1 ? name : $"{name} ({i})") + ".lnk");
            if (taken.ContainsKey(path)) continue;
            // Başkasına ait (bizim oluşturmadığımız) bir dosyanın üzerine yazma
            if (File.Exists(path) && !old.ContainsKey(path)) continue;
            // Bizim ama başka makronun kısayolu
            if (old.TryGetValue(path, out var stamp) && !stamp.StartsWith(id + "|", StringComparison.Ordinal)
                && Store.Find(Guid.TryParse(stamp.Split('|')[0], out var g) ? g : Guid.Empty)?.Trigger?.Kind == "shortcut") continue;
            return path;
        }
    }

    public static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => bad.Contains(c) ? ' ' : c).ToArray()).Trim().TrimEnd('.');
        if (s.Length > 60) s = s[..60].Trim();
        return s.Length == 0 ? "Triggo" : s;
    }

    static Dictionary<string, string> Load()
    {
        try
        {
            return File.Exists(ManifestFile)
                ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(ManifestFile)) is { } d
                    ? new Dictionary<string, string>(d, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase)
                : new(StringComparer.OrdinalIgnoreCase);
        }
        catch { return new(StringComparer.OrdinalIgnoreCase); }
    }

    static void Save(Dictionary<string, string> d)
    {
        if (d.Count == 0) { try { File.Delete(ManifestFile); } catch { } return; }
        File.WriteAllText(ManifestFile, JsonSerializer.Serialize(d, new JsonSerializerOptions { WriteIndented = true }));
    }

    // ---------------- .lnk oluşturma (IShellLink) ----------------

    [ComImport, Guid("00021401-0000-0000-C000-000000000046")] class ShellLinkCom { }

    [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
    interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int max, IntPtr fd, int flags);
        void GetIDList(out IntPtr pidl);
        void SetIDList(IntPtr pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder name, int max);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int max);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int max);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int cmd);
        void SetShowCmd(int cmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int max, out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, int reserved);
        void Resolve(IntPtr hwnd, int flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    static void Create(string path, string exe, string args, string description, string? icon)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var link = (IShellLinkW)new ShellLinkCom();
        try
        {
            link.SetPath(exe);
            link.SetArguments(args);
            link.SetWorkingDirectory(Path.GetDirectoryName(exe) ?? "");
            link.SetDescription(Loc.F("Triggo: {0}", "Triggo: {0}", description));
            link.SetIconLocation(icon != null && File.Exists(icon) ? icon : exe, 0);
            ((IPersistFile)link).Save(path, true);
        }
        finally { Marshal.ReleaseComObject(link); }
    }
}
