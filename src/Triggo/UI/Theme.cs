using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Triggo.UI;

/// <summary>
/// Açık / koyu tema. Renkler uygulama kaynaklarına yazılır; arayüz bunlara
/// DynamicResource ile bağlı olduğu için değişiklik yeniden başlatmadan anında görünür.
/// "system" seçiliyse Windows'un uygulama temasını takip eder.
/// </summary>
public static class Theme
{
    public static bool IsLight { get; private set; }
    public static event Action? Changed;

    static readonly Dictionary<string, string> Dark = new()
    {
        ["BgBrush"] = "#0E1016", ["SurfaceBrush"] = "#141720", ["Surface2Brush"] = "#1A1E29", ["Surface3Brush"] = "#222736",
        ["HoverBrush"] = "#262C3D", ["BorderBrush"] = "#262B3A", ["Border2Brush"] = "#363D52",
        ["TextBrush"] = "#ECEEF5", ["SubBrush"] = "#8C93A8", ["FaintBrush"] = "#5D6478",
        ["AccentBrush"] = "#8B6DFF", ["AccentSoftBrush"] = "#2A7C5CFF",
        ["TriggerBrush"] = "#FFB547", ["TriggerSoftBrush"] = "#22FFB547",
        ["CondBrush"] = "#4FB0FF", ["CondSoftBrush"] = "#224FB0FF",
        ["ActionBrush"] = "#2EE6A6", ["ActionSoftBrush"] = "#222EE6A6",
        ["DangerBrush"] = "#FF5C7A", ["DangerSoftBrush"] = "#22FF5C7A",
        ["ThumbBrush"] = "#3A4156", ["KnobOffBrush"] = "#B8BED0", ["DimBrush"] = "#C0050609",
    };

    static readonly Dictionary<string, string> Light = new()
    {
        ["BgBrush"] = "#F3F4F9", ["SurfaceBrush"] = "#FFFFFF", ["Surface2Brush"] = "#F4F5FA", ["Surface3Brush"] = "#EAECF3",
        ["HoverBrush"] = "#ECEEF6", ["BorderBrush"] = "#E2E5EE", ["Border2Brush"] = "#CBD1DE",
        ["TextBrush"] = "#151924", ["SubBrush"] = "#5A6175", ["FaintBrush"] = "#8D94A6",
        ["AccentBrush"] = "#6A48F0", ["AccentSoftBrush"] = "#1C6A48F0",
        ["TriggerBrush"] = "#B96B00", ["TriggerSoftBrush"] = "#24FFA31A",
        ["CondBrush"] = "#1B72C9", ["CondSoftBrush"] = "#1C1B8FF0",
        ["ActionBrush"] = "#06875D", ["ActionSoftBrush"] = "#1C0CB37C",
        ["DangerBrush"] = "#D42A48", ["DangerSoftBrush"] = "#1AE0344F",
        ["ThumbBrush"] = "#C4CAD7", ["KnobOffBrush"] = "#8F96A8", ["DimBrush"] = "#73182033",
    };

    /// <summary>setting: "system", "light" ya da "dark".</summary>
    public static void Apply(string setting)
    {
        IsLight = setting == "light" || (setting != "dark" && SystemPrefersLight());
        var res = Application.Current.Resources;
        foreach (var (key, hex) in IsLight ? Light : Dark)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            res[key] = b;
        }
        Changed?.Invoke();
    }

    public static bool SystemPrefersLight()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 1;
        }
        catch { return false; }
    }

    /// <summary>Windows teması değişince (ayar "system" ise) uygulamayı da değiştir.</summary>
    public static void FollowSystem(Func<string> currentSetting)
    {
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category != UserPreferenceCategory.General || currentSetting() != "system") return;
            Application.Current.Dispatcher.BeginInvoke(() =>
            {
                if (SystemPrefersLight() != IsLight) Apply("system");
            });
        };
    }
}
