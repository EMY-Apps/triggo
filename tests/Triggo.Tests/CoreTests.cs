using System;
using System.IO;
using System.Linq;
using Triggo.Core;
using Xunit;

namespace Triggo.Tests;

/// <summary>
/// Motorun ekrana/klavyeye dokunmayan mantığını sınar: tuş çözümleme, şifreleme,
/// değişkenler, koşullar, katalog ve şablonlar. Gerçek tuş/fare göndermez.
/// </summary>
public class CoreTests
{
    const uint ALT = 1, CTRL = 2, SHIFT = 4, WIN = 8;

    [Theory]
    [InlineData("Ctrl + Alt + P", CTRL | ALT, 'P')]
    [InlineData("Ctrl + Shift + Esc", CTRL | SHIFT, 0x1B)]
    [InlineData("Win + D", WIN, 'D')]
    [InlineData("F5", 0u, 0x74)]
    [InlineData("Alt + F4", ALT, 0x73)]
    [InlineData("Ctrl+Alt+K", CTRL | ALT, 'K')]
    [InlineData("Ctrl + 1", CTRL, '1')]
    public void ParsesHotkeys(string combo, uint mods, int vk)
    {
        var (m, k) = InputSim.ParseHotkey(combo);
        Assert.Equal(mods, m);
        Assert.Equal(vk, k);
    }

    [Theory]
    [InlineData("Enter", 0x0D)]
    [InlineData("Space", 0x20)]
    [InlineData("Backspace", 0x08)]
    [InlineData("PageDown", 0x22)]
    [InlineData("MediaPlayPause", 0xB3)]
    [InlineData("Num5", 0x65)]
    [InlineData("F12", 0x7B)]
    [InlineData("a", 'A')]
    public void ParsesKeyNames(string name, int vk) => Assert.Equal(vk, InputSim.ParseKey(name));

    [Fact]
    public void UnknownKeyIsZero() => Assert.Equal(0, InputSim.ParseKey("NotAKey"));

    [Fact]
    public void KeyNamesRoundTrip()
    {
        foreach (var k in new[] { System.Windows.Input.Key.A, System.Windows.Input.Key.D7, System.Windows.Input.Key.F9,
                     System.Windows.Input.Key.Escape, System.Windows.Input.Key.Return, System.Windows.Input.Key.Next })
        {
            var name = InputSim.KeyName(k);
            Assert.Equal(System.Windows.Input.KeyInterop.VirtualKeyFromKey(k), InputSim.ParseKey(name));
        }
    }

    [Theory]
    [InlineData("500,300", 500, 300)]
    [InlineData("12, 34", 12, 34)]
    [InlineData("-50,20", -50, 20)]
    public void ParsesPoints(string s, int x, int y) => Assert.Equal((x, y), InputSim.ParsePoint(s));

    [Fact]
    public void SecretRoundTripsAndHidesPlainText()
    {
        const string pass = "Gizli-Şifre_123!";
        var stored = Secret.Protect(pass);
        Assert.StartsWith("dpapi:", stored);
        Assert.DoesNotContain(pass, stored);
        Assert.Equal(pass, Secret.Unprotect(stored));
        Assert.Equal("", Secret.Protect(""));
    }

    [Fact]
    public void ExpandsVariables()
    {
        var now = DateTime.Now;
        Assert.Equal(now.ToString("dd.MM.yyyy"), Engine.Expand("{tarih}"));
        Assert.Equal(Environment.UserName, Engine.Expand("{kullanici}"));
        Assert.Equal("düz metin", Engine.Expand("düz metin"));
    }

    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "chrome")]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("  notepad ", "notepad")]
    [InlineData("\"C:\\x\\Game.EXE\"", "Game")]
    public void NormalizesAppNames(string input, string expected) => Assert.Equal(expected, Engine.NormalizeApp(input));

    [Fact]
    public void AppMatchIsCaseInsensitive()
    {
        Assert.True(Engine.AppMatches("Chrome", "chrome.exe"));
        Assert.False(Engine.AppMatches("chrome", ""));
    }

    [Fact]
    public void ConditionsRespectNegate()
    {
        var always = new Step { Kind = "weekdays", Args = { ["days"] = "1234567" } };
        var m = new Macro { Conditions = { always } };
        Assert.True(Engine.ConditionsMet(m));
        always.Negate = true;
        Assert.False(Engine.ConditionsMet(m));
    }

    [Fact]
    public void TimeRangeAcrossMidnight()
    {
        var now = DateTime.Now.TimeOfDay;
        var from = now.Add(TimeSpan.FromMinutes(-30)).ToString(@"hh\:mm");
        var to = now.Add(TimeSpan.FromMinutes(30)).ToString(@"hh\:mm");
        var m = new Macro { Conditions = { new Step { Kind = "timeBetween", Args = { ["from"] = from, ["to"] = to } } } };
        Assert.True(Engine.ConditionsMet(m));
    }

    [Fact]
    public void CatalogKindsAreUniqueAndSummariesWork()
    {
        Assert.Equal(Catalog.All.Count, Catalog.All.Select(d => d.Kind).Distinct().Count());
        foreach (var d in Catalog.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(d.Title));
            var s = d.NewStep();
            Catalog.Summarize(s); // varsayılanlarla bile hata vermemeli
        }
        Assert.Equal(21, Catalog.Of(Cat.Trigger).Count());
        Assert.Equal(12, Catalog.Of(Cat.Condition).Count());
        Assert.Equal(39, Catalog.Of(Cat.Action).Count());
    }

    [Fact]
    public void TemplatesUseKnownSteps()
    {
        foreach (var t in Templates.All)
        {
            var m = t.Make();
            Assert.NotNull(m.Trigger);
            Assert.NotEmpty(m.Actions);
            foreach (var s in new[] { m.Trigger! }.Concat(m.Conditions).Concat(m.Actions))
                Assert.NotNull(Catalog.Get(s.Kind));
        }
    }

    [Fact]
    public void ExportStripsPasswords()
    {
        Store.ReadOnly = true;
        var m = new Macro { Name = "t", Trigger = new Step { Kind = "manual" },
            Actions = { new Step { Kind = "typeSecret", Args = { ["secret"] = Secret.Protect("abc") } } } };
        Store.Macros.Add(m);
        var file = Path.Combine(AppContext.BaseDirectory, "export-test.json");
        try
        {
            Store.Export(file);
            var json = File.ReadAllText(file);
            Assert.DoesNotContain("dpapi:", json);
            Assert.StartsWith("dpapi:", m.Actions[0].Args["secret"]); // asıl makro bozulmadı
        }
        finally
        {
            Store.Macros.Remove(m);
            File.Delete(file);
        }
    }

    [Fact]
    public void MacroCloneIsDeep()
    {
        var m = new Macro { Trigger = new Step { Kind = "hotkey", Args = { ["keys"] = "Ctrl + A" } } };
        var c = m.Clone();
        c.Trigger!.Args["keys"] = "Ctrl + B";
        Assert.Equal("Ctrl + A", m.Trigger.Args["keys"]);
    }
}
