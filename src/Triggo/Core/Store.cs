using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Microsoft.Win32;

namespace Triggo.Core;

/// <summary>
/// Makroları ve ayarları JSON olarak saklar. Taşınabilir: her şey Triggo.exe'nin yanındaki
/// "data" klasöründe durur; klasörü kopyalamak makroları da taşır, silmek her şeyi kaldırır.
/// </summary>
public static class Store
{
    public static readonly string Dir = Path.Combine(AppContext.BaseDirectory, "data");
    static string MacrosFile => Path.Combine(Dir, "macros.json");
    static string SettingsFile => Path.Combine(Dir, "settings.json");
    public static string LogFile => Path.Combine(Dir, "triggo.log");

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static List<Macro> Macros { get; private set; } = new();
    public static AppSettings Settings { get; private set; } = new();

    public static event Action? Changed;

    /// <summary>Görüntü alma modu: hiçbir şey diske yazılmaz.</summary>
    public static bool ReadOnly { get; set; }

    public static void Load()
    {
        if (!ReadOnly) Directory.CreateDirectory(Dir);
        Settings = Read<AppSettings>(SettingsFile) ?? new AppSettings();
        Macros = Read<List<Macro>>(MacrosFile) ?? new List<Macro>();
    }

    static T? Read<T>(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<T>(File.ReadAllText(file, Encoding.UTF8), Json) : default; }
        catch (Exception ex)
        {
            Log($"Okunamadı {file}: {ex.Message}");
            try { File.Copy(file, file + ".bozuk", true); } catch { }
            return default;
        }
    }

    static void Write(string file, object value)
    {
        if (ReadOnly) return;
        Directory.CreateDirectory(Dir);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Json), Encoding.UTF8);
        File.Move(tmp, file, true); // atomik: yarıda kalan yazma dosyayı bozmaz
    }

    public static void SaveMacros() { Write(MacrosFile, Macros); Changed?.Invoke(); }
    public static void SaveSettings() => Write(SettingsFile, Settings);

    public static void Upsert(Macro m)
    {
        var i = Macros.FindIndex(x => x.Id == m.Id);
        if (i >= 0) Macros[i] = m; else Macros.Insert(0, m);
        SaveMacros();
    }

    public static void Delete(Guid id) { Macros.RemoveAll(x => x.Id == id); SaveMacros(); }

    public static Macro? Find(Guid id) => Macros.FirstOrDefault(m => m.Id == id);

    // ---------- İçe / dışa aktarma ----------
    /// <summary>Şifreler başka bilgisayarda çözülemeyeceği için dışa aktarırken boşaltılır.</summary>
    public static void Export(string file)
    {
        var copy = Macros.Select(m => m.Clone()).ToList();
        foreach (var a in copy.SelectMany(m => m.Actions).Where(a => a.Kind == "typeSecret")) a.Args["secret"] = "";
        File.WriteAllText(file, JsonSerializer.Serialize(copy, Json), Encoding.UTF8);
    }

    public static int Import(string file)
    {
        var list = JsonSerializer.Deserialize<List<Macro>>(File.ReadAllText(file, Encoding.UTF8), Json) ?? new();
        foreach (var m in list)
        {
            if (Macros.Any(x => x.Id == m.Id)) m.Id = Guid.NewGuid();
            Macros.Add(m);
        }
        SaveMacros();
        return list.Count;
    }

    // ---------- Windows ile başlat ----------
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static void ApplyStartup()
    {
        if (ReadOnly) return;
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (k == null) return;
            // Uygulamanın eski adı "Makro" idi: o adla kalan başlangıç kaydını temizle
            k.DeleteValue("Makro", false);
            if (Settings.StartWithWindows && Environment.ProcessPath is { } exe)
                k.SetValue("Triggo", $"\"{exe}\" --tray");
            else
                k.DeleteValue("Triggo", false);
        }
        catch (Exception ex) { Log("Başlangıç ayarı: " + ex.Message); }
    }

    public static void Log(string msg)
    {
        if (ReadOnly) return;
        try
        {
            Directory.CreateDirectory(Dir);
            var fi = new FileInfo(LogFile);
            if (fi.Exists && fi.Length > 512 * 1024) fi.Delete();
            File.AppendAllText(LogFile, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {msg}{Environment.NewLine}");
        }
        catch { }
    }
}

/// <summary>Şifreleri Windows DPAPI ile (sadece bu kullanıcı çözebilir) şifreler.</summary>
public static class Secret
{
    const string Prefix = "dpapi:";

    public static bool IsProtected(string v) => v.StartsWith(Prefix, StringComparison.Ordinal);

    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        var bytes = Encoding.UTF8.GetBytes(plain);
        return Prefix + Convert.ToBase64String(Run(bytes, true));
    }

    public static string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        if (!IsProtected(stored)) return stored;
        var raw = Convert.FromBase64String(stored[Prefix.Length..]);
        return Encoding.UTF8.GetString(Run(raw, false));
    }

    static byte[] Run(byte[] data, bool protect)
    {
        var input = new Native.Win32.DATA_BLOB();
        var output = new Native.Win32.DATA_BLOB();
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(data, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            input.cbData = data.Length;
            input.pbData = handle.AddrOfPinnedObject();
            const int CRYPTPROTECT_UI_FORBIDDEN = 1;
            var ok = protect
                ? Native.Win32.CryptProtectData(ref input, "Triggo", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output)
                : Native.Win32.CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output);
            if (!ok) throw new InvalidOperationException(Loc.S("Şifre çözülemedi (başka bir bilgisayardan mı geldi?)", "Could not decrypt (from another PC?)"));
            var result = new byte[output.cbData];
            System.Runtime.InteropServices.Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        finally
        {
            handle.Free();
            if (output.pbData != IntPtr.Zero) Native.Win32.LocalFree(output.pbData);
        }
    }
}
