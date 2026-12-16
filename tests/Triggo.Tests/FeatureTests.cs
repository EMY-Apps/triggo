using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Triggo.Core;
using Xunit;

// Dil (Loc) genel bir durum: testler birbirini bozmasın diye sırayla çalışır
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Triggo.Tests;

public class FeatureTests
{
    static string Root
    {
        get
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null && !File.Exists(Path.Combine(d.FullName, "Triggo.sln"))) d = d.Parent;
            return d?.FullName ?? throw new InvalidOperationException("Triggo.sln bulunamadı");
        }
    }

    static string Src(string rel) => File.ReadAllText(Path.Combine(Root, "src", "Triggo", rel));

    // ---------------- Katalog ve motor ----------------

    [Fact]
    public void EveryActionAndConditionIsHandledByTheEngine()
    {
        var engine = Src(Path.Combine("Core", "Engine.cs"));
        foreach (var d in Catalog.Of(Cat.Action))
            Assert.True(engine.Contains($"case \"{d.Kind}\":") || engine.Contains($"Kind == \"{d.Kind}\""), $"Motor bu eylemi bilmiyor: {d.Kind}");
        foreach (var d in Catalog.Of(Cat.Condition))
            Assert.True(engine.Contains($"\"{d.Kind}\" =>"), $"Motor bu koşulu bilmiyor: {d.Kind}");
    }

    [Fact]
    public void EveryTriggerIsListenedFor()
    {
        var host = Src(Path.Combine("Core", "Triggers.cs")) + Src("App.xaml.cs") + Src(Path.Combine("Core", "Shortcuts.cs"));
        foreach (var d in Catalog.Of(Cat.Trigger).Where(d => d.Kind != "manual"))
            Assert.True(host.Contains($"\"{d.Kind}\""), $"Bu tetikleyiciyi dinleyen yok: {d.Kind}");
    }

    [Fact]
    public void EveryGroupHasABasicStepOrIsAllAdvanced()
    {
        // Seçicide her grup en az bir temel adımla açılmalı ki gruplar boş görünmesin
        foreach (var cat in new[] { Cat.Trigger, Cat.Condition, Cat.Action })
            foreach (var g in Catalog.Of(cat).GroupBy(d => d.Group))
                Assert.True(g.Any(d => !d.Advanced), $"{cat} / {g.Key}: hepsi gelişmiş");
    }

    [Fact]
    public void RequiredFieldsAreNeverHiddenUnderTheArrow()
    {
        // "Daha fazla" okunun altındaki bir alan boş bırakılınca form hata vermemeli
        foreach (var d in Catalog.All)
            foreach (var f in d.Fields.Where(f => f.Advanced))
                Assert.True(f.Optional || f.Default.Length > 0 || f.Type == FT.Bool, $"{d.Kind}.{f.Key}");
    }

    [Fact]
    public void CommonFieldsOnlyForActions()
    {
        Assert.Empty(Catalog.CommonFields(Cat.Trigger));
        Assert.Empty(Catalog.CommonFields(Cat.Condition));
        Assert.All(Catalog.CommonFields(Cat.Action), f => Assert.StartsWith("_", f.Key));
    }

    [Fact]
    public void MacroOptionsSurviveClone()
    {
        var m = new Macro { WhenRunning = "restart", CooldownSec = 30, NotifyOnRun = true };
        var c = m.Clone();
        Assert.Equal("restart", c.WhenRunning);
        Assert.Equal(30, c.CooldownSec);
        Assert.True(c.NotifyOnRun);
    }

    // ---------------- Kısayollar ----------------

    [Theory]
    [InlineData("Not defteri", "Not defteri")]
    [InlineData("a/b:c*d?", "a b c d")]
    [InlineData("   ", "Triggo")]
    [InlineData("Bitti...", "Bitti")]
    public void ShortcutNamesAreSafe(string name, string expected) => Assert.Equal(expected, Shortcuts.SafeName(name));

    // ---------------- Sesli komut ----------------

    [Theory]
    [InlineData("Not Defterini AÇ!", "not defterini aç")]
    [InlineData("  IŞIKLARI   kapat. ", "ışıkları kapat")]
    [InlineData("İnternet'i aç", "internet i aç")]
    public void VoiceNormalizesTurkish(string input, string expected)
    {
        Loc.SetLanguage("tr");
        Assert.Equal(expected, Voice.Normalize(input));
    }

    [Fact]
    public void VoiceMatchesOnlyKnownPhrases()
    {
        Loc.SetLanguage("tr");
        var phrases = new[] { "not defterini aç", "sesi başlat" };
        Assert.Equal("sesi başlat", Voice.Match("Sesi başlat", phrases));
        Assert.Null(Voice.Match("sesi", phrases));
        Assert.Null(Voice.Match("", phrases));
        Assert.Equal("打开 记事本", Voice.Match("打开记事本", new[] { "打开 记事本" })); // boşluksuz diller
    }

    [Fact]
    public void VoiceParsesRecognizerResults()
    {
        var r = Voice.Parse("""{"result":[{"conf":0.9,"word":"not"},{"conf":0.7,"word":"defterini"},{"conf":1.0,"word":"[unk]"}],"text":"[unk] not defterini","spk":[0.5,-0.5,1.0],"spk_frames":200}""");
        Assert.Equal("not defterini", r.Text);
        Assert.Equal(0.8, r.Confidence, 3);
        Assert.Equal(new[] { 0.5f, -0.5f, 1.0f }, r.Speaker);
        Assert.Equal("", Voice.Parse("bozuk json").Text);
        Assert.Equal("", Voice.Parse("""{"text":""}""").Text);
    }

    [Fact]
    public void VoicePrintAcceptsOwnerAndRejectsStranger()
    {
        var rnd = new Random(7);
        float[] Around(float[] c, double noise) => c.Select(x => (float)(x + (rnd.NextDouble() - 0.5) * noise)).ToArray();
        var owner = Enumerable.Range(0, 128).Select(_ => (float)(rnd.NextDouble() - 0.5)).ToArray();
        var stranger = Enumerable.Range(0, 128).Select(_ => (float)(rnd.NextDouble() - 0.5)).ToArray();

        var print = Voice.BuildPrint(new[] { Around(owner, 0.3), Around(owner, 0.3), Around(owner, 0.3) });
        Assert.InRange(print.Threshold, 0.45, 0.72);
        Assert.True(Voice.CosineDistance(Around(owner, 0.3), print.Vector) < print.Threshold);
        Assert.True(Voice.CosineDistance(stranger, print.Vector) > print.Threshold);
        Assert.Equal(2, Voice.CosineDistance(new float[3], new float[4]));
    }

    [Fact]
    public void VoiceModelsAreKnown()
    {
        Assert.Equal(Voice.Models.Length, Voice.Models.Select(m => m.Lang).Distinct().Count());
        Assert.All(Voice.Models, m => Assert.StartsWith("vosk-model-small-", m.Folder));
        Assert.Equal("en", Voice.ModelFor("xx").Lang);
    }

    // ---------------- Diller ----------------

    [Fact]
    public void HundredLanguages()
    {
        Assert.Equal(100, Languages.All.Length);
        Assert.Equal(100, Languages.All.Select(l => l.Code.ToLowerInvariant()).Distinct().Count());
        Assert.Contains(Languages.All, l => l.Code == "ar" && l.Rtl);
        Assert.Contains(Languages.All, l => l.Code == "tr" && !l.Rtl);
    }

    [Fact]
    public void FormatsInEveryLanguageWithoutCrashing()
    {
        try
        {
            foreach (var l in Languages.All)
            {
                Loc.SetLanguage(l.Code);
                Assert.Contains("3", Loc.F("{0} makro eklendi", "{0} macros imported", 3));
                Assert.Equal(7, Loc.DayNames().Length);
                Assert.All(Loc.DayNames(), d => Assert.False(string.IsNullOrWhiteSpace(d)));
                foreach (var d in Catalog.All) Catalog.Summarize(d.NewStep());
            }
        }
        finally { Loc.SetLanguage("tr"); }
    }

    [Fact]
    public void TurkishAndEnglishPick()
    {
        try
        {
            Loc.SetLanguage("tr");
            Assert.Equal("Kaydet", Loc.S("Kaydet", "Save"));
            Assert.Equal("Kaydet", Loc.Pick("Kaydet|Save"));
            Loc.SetLanguage("en");
            Assert.Equal("Save", Loc.Pick("Kaydet|Save"));
            Assert.Equal("5 macros", Loc.F("{0} makro", "{0} macros", 5));
        }
        finally { Loc.SetLanguage("tr"); }
    }

    static readonly Regex Placeholder = new(@"(?<!\{)\{(\d+)(?:[,:][^}]*)?\}(?!\})");

    [Fact]
    public void TranslationFilesAreValid()
    {
        var dir = Path.Combine(Root, "src", "Triggo", "Lang");
        var keys = JsonSerializer.Deserialize<List<string>>(File.ReadAllText(Path.Combine(dir, "_keys.json")))!.ToHashSet();
        Assert.True(keys.Count > 500);
        foreach (var file in Directory.GetFiles(dir, "*.json").Where(f => !Path.GetFileName(f).StartsWith("_")))
        {
            var code = Path.GetFileNameWithoutExtension(file);
            Assert.NotNull(Languages.Find(code));
            var table = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
            foreach (var (k, v) in table)
            {
                if (v.Length == 0) continue;
                var a = Placeholder.Matches(k).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x);
                var b = Placeholder.Matches(v).Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x);
                Assert.True(a.SequenceEqual(b), $"{code}: yer tutucular farklı: {k} → {v}");
            }
        }
    }
}
