using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Devices.Radios;
using Windows.Networking.Connectivity;

namespace Triggo.Core;

/// <summary>
/// Windows ayarlarını okur ve değiştirir: Wi-Fi, Bluetooth, ses, mikrofon, parlaklık, tema, güç modu, duvar kağıdı.
/// Her şey resmi Windows API'leriyle yapılır; desteklenmeyen donanımda sessizce null / false döner.
/// Herhangi bir iş parçacığından çağrılabilir.
/// </summary>
public static class SystemCtl
{
    // ---------------- Wi-Fi / Bluetooth (Windows.Devices.Radios) ----------------

    static IReadOnlyList<Radio>? _radios;
    static DateTime _radiosAt;
    static readonly object RadioLock = new();

    static Radio? FindRadio(string kind)
    {
        var k = kind == "bluetooth" ? RadioKind.Bluetooth : RadioKind.WiFi;
        lock (RadioLock)
        {
            if (_radios == null || (DateTime.Now - _radiosAt).TotalSeconds > 60)
            {
                try
                {
                    _radios = Task.Run(async () =>
                    {
                        try { await Radio.RequestAccessAsync(); } catch { }
                        return await Radio.GetRadiosAsync();
                    }).GetAwaiter().GetResult();
                }
                catch (Exception ex) { Store.Log("Radyolar okunamadı: " + ex.Message); _radios = Array.Empty<Radio>(); }
                _radiosAt = DateTime.Now;
            }
            return _radios.FirstOrDefault(r => r.Kind == k);
        }
    }

    /// <summary>"wifi" ya da "bluetooth" açık mı? Cihaz yoksa null.</summary>
    public static bool? RadioOn(string kind)
    {
        try { return FindRadio(kind) is { } r ? r.State == RadioState.On : null; }
        catch { return null; }
    }

    /// <summary>mode: "on", "off", "toggle". Cihaz yoksa ya da izin verilmezse false.</summary>
    public static bool SetRadio(string kind, string mode)
    {
        var r = FindRadio(kind);
        if (r == null) return false;
        var on = mode switch { "on" => true, "off" => false, _ => r.State != RadioState.On };
        var res = Task.Run(async () => await r.SetStateAsync(on ? RadioState.On : RadioState.Off)).GetAwaiter().GetResult();
        return res == RadioAccessStatus.Allowed;
    }

    // ---------------- Bağlı Wi-Fi ağı ----------------

    /// <summary>Bağlı olunan Wi-Fi ağının adı (yoksa ""). Konum izni gerektirmeyen profil adı kullanılır.</summary>
    public static string WifiNetwork()
    {
        try
        {
            foreach (var p in NetworkInformation.GetConnectionProfiles())
                if (p.IsWlanConnectionProfile && p.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)
                    return p.ProfileName ?? "";
        }
        catch { }
        return "";
    }

    public static bool InternetOn()
    {
        try { return NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel() == NetworkConnectivityLevel.InternetAccess; }
        catch { return System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable(); }
    }

    /// <summary>Daha önce bağlanılmış (kayıtlı) bir Wi-Fi ağına bağlanır ya da bağlantıyı keser (name boşsa).</summary>
    public static void WifiConnect(string name)
    {
        var args = name.Length == 0 ? "wlan disconnect" : $"wlan connect name=\"{name.Replace("\"", "")}\"";
        using var p = Process.Start(new ProcessStartInfo("netsh.exe", args) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true });
        p?.WaitForExit(8000);
    }

    // ---------------- Ses ve mikrofon (Core Audio) ----------------

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class MMDeviceEnumeratorCom { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);
        int UnregisterControlChangeNotify(IntPtr notify);
        int GetChannelCount(out uint count);
        int SetMasterVolumeLevel(float levelDb, ref Guid ctx);
        int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        int GetMasterVolumeLevel(out float levelDb);
        int GetMasterVolumeLevelScalar(out float level);
        int SetChannelVolumeLevel(uint channel, float levelDb, ref Guid ctx);
        int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid ctx);
        int GetChannelVolumeLevel(uint channel, out float levelDb);
        int GetChannelVolumeLevelScalar(uint channel, out float level);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    static IAudioEndpointVolume? Endpoint(bool mic)
    {
        try
        {
            var en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
            if (en.GetDefaultAudioEndpoint(mic ? 1 : 0, 1 /*eMultimedia*/, out var dev) != 0 || dev == null) return null;
            var iid = typeof(IAudioEndpointVolume).GUID;
            dev.Activate(ref iid, 23 /*CLSCTX_ALL*/, IntPtr.Zero, out var o);
            return o as IAudioEndpointVolume;
        }
        catch { return null; }
    }

    /// <summary>Hoparlör ses seviyesi 0–100 (cihaz yoksa null).</summary>
    public static int? Volume()
    {
        var ep = Endpoint(false);
        if (ep == null || ep.GetMasterVolumeLevelScalar(out var v) != 0) return null;
        return (int)Math.Round(v * 100);
    }

    public static void SetVolume(int percent)
    {
        var ep = Endpoint(false);
        if (ep == null) return;
        var g = Guid.Empty;
        ep.SetMasterVolumeLevelScalar(Math.Clamp(percent, 0, 100) / 100f, ref g);
        if (percent > 0) ep.SetMute(false, ref g);
    }

    /// <summary>Hoparlör (mic = false) ya da mikrofon (mic = true) sessizde mi?</summary>
    public static bool? Muted(bool mic)
    {
        var ep = Endpoint(mic);
        if (ep == null || ep.GetMute(out var m) != 0) return null;
        return m;
    }

    /// <summary>mode: "on" (sessize al), "off" (sesi aç), "toggle".</summary>
    public static void SetMuted(bool mic, string mode)
    {
        var ep = Endpoint(mic);
        if (ep == null) return;
        ep.GetMute(out var now);
        var g = Guid.Empty;
        ep.SetMute(mode switch { "on" => true, "off" => false, _ => !now }, ref g);
    }

    // ---------------- Ekran parlaklığı (dizüstü ve bazı monitörler) ----------------

    public static int? Brightness()
    {
        try
        {
            using var s = new ManagementObjectSearcher(new ManagementScope(@"root\WMI"), new SelectQuery("WmiMonitorBrightness"));
            foreach (ManagementObject o in s.Get()) using (o) return Convert.ToInt32(o["CurrentBrightness"]);
        }
        catch { }
        return null;
    }

    /// <summary>Parlaklığı yüzde olarak ayarlar. Harici masaüstü monitörlerin çoğu desteklemez: false döner.</summary>
    public static bool SetBrightness(int percent)
    {
        try
        {
            using var mc = new ManagementClass(new ManagementScope(@"root\WMI"), new ManagementPath("WmiMonitorBrightnessMethods"), null);
            var any = false;
            foreach (ManagementObject o in mc.GetInstances())
                using (o) { o.InvokeMethod("WmiSetBrightness", new object[] { (uint)1, (byte)Math.Clamp(percent, 0, 100) }); any = true; }
            return any;
        }
        catch { return false; }
    }

    // ---------------- Koyu / açık tema ----------------

    const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public static bool DarkMode()
    {
        using var k = Registry.CurrentUser.OpenSubKey(Personalize);
        return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
    }

    /// <summary>mode: "dark", "light", "toggle". Uygulamalar ve Windows birlikte değişir.</summary>
    public static void SetDarkMode(string mode)
    {
        var dark = mode switch { "dark" => true, "light" => false, _ => !DarkMode() };
        using (var k = Registry.CurrentUser.CreateSubKey(Personalize))
        {
            k.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            k.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
        }
        SendMessageTimeout(new IntPtr(0xFFFF), 0x001A /*WM_SETTINGCHANGE*/, IntPtr.Zero, "ImmersiveColorSet", 2 /*SMTO_ABORTIFHUNG*/, 1000, out _);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);

    // ---------------- Güç modu ----------------

    [DllImport("powrprof.dll")] static extern uint PowerSetActiveOverlayScheme(ref Guid overlay);

    /// <summary>mode: "saver" (en iyi pil), "balanced", "performance" (en iyi performans).</summary>
    public static void SetPowerMode(string mode)
    {
        // Windows 10/11 "Güç modu" kaydırıcısı
        var overlay = mode switch
        {
            "saver" => new Guid("961cc777-2547-4f9d-8174-7d86181b8a7a"),
            "performance" => new Guid("ded574b5-45a0-4f42-8737-46345c09c238"),
            _ => Guid.Empty,
        };
        try { if (PowerSetActiveOverlayScheme(ref overlay) == 0) return; } catch { }

        // Eski sistemler: klasik güç planı
        var plan = mode switch
        {
            "saver" => "a1841308-3541-4fab-bc81-f71556f20b4a",
            "performance" => "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c",
            _ => "381b4222-f694-41f0-9685-ff5bb260df2e",
        };
        using var p = Process.Start(new ProcessStartInfo("powercfg.exe", "/setactive " + plan) { CreateNoWindow = true, UseShellExecute = false });
        p?.WaitForExit(5000);
    }

    // ---------------- Duvar kağıdı ----------------

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool SystemParametersInfo(uint action, uint param, string pvParam, uint winIni);

    public static bool SetWallpaper(string path) =>
        SystemParametersInfo(0x0014 /*SPI_SETDESKWALLPAPER*/, 0, path, 0x01 | 0x02);

    // ---------------- Pil ----------------

    /// <summary>Pil yüzdesi (pil yoksa null).</summary>
    public static int? BatteryPercent()
    {
        var ps = System.Windows.Forms.SystemInformation.PowerStatus;
        if (ps.BatteryChargeStatus.HasFlag(System.Windows.Forms.BatteryChargeStatus.NoSystemBattery) || ps.BatteryLifePercent is < 0 or > 1) return null;
        return (int)Math.Round(ps.BatteryLifePercent * 100);
    }

    // ---------------- "Ayar değişince" tetikleyicisi için anlık durum ----------------

    /// <summary>İzlenebilen her ayarın şu anki durumu: "wifi" → "on"/"off" gibi. Okunamayanlar listede olmaz.</summary>
    public static Dictionary<string, string> Snapshot(ICollection<string> wanted)
    {
        var d = new Dictionary<string, string>();
        string OnOff(bool b) => b ? "on" : "off";
        if (wanted.Contains("wifi") && RadioOn("wifi") is { } w) d["wifi"] = OnOff(w);
        if (wanted.Contains("bluetooth") && RadioOn("bluetooth") is { } b) d["bluetooth"] = OnOff(b);
        if (wanted.Contains("mute") && Muted(false) is { } m) d["mute"] = OnOff(m);
        if (wanted.Contains("mic") && Muted(true) is { } mic) d["mic"] = OnOff(mic);
        if (wanted.Contains("dark")) d["dark"] = OnOff(DarkMode());
        if (wanted.Contains("internet")) d["internet"] = OnOff(InternetOn());
        if (wanted.Contains("ssid")) d["ssid"] = WifiNetwork();
        return d;
    }
}
