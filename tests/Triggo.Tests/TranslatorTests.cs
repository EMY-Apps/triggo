using System;
using System.Linq;
using System.Threading.Tasks;
using Triggo.Core;
using Xunit;
using Xunit.Abstractions;

namespace Triggo.Tests;

public class TranslatorTests
{
    readonly ITestOutputHelper _out;
    public TranslatorTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Answer_segments_are_joined()
    {
        var json = """[[["Hello world. ","Merhaba dünya. ",null,null,3],["How are you?","Nasılsın?",null,null,3]],null,"tr",null,null,null,1]""";
        Assert.Equal("Hello world. How are you?", Translator.Parse(json));
        Assert.Throws<InvalidOperationException>(() => Translator.Parse("bozuk"));
        Assert.Throws<InvalidOperationException>(() => Translator.Parse("[null]"));
    }

    [Fact]
    public void Long_text_is_split_without_losing_anything()
    {
        var text = string.Join("\n", Enumerable.Range(0, 400).Select(i => $"Satır {i}: " + new string('x', i % 50))) + "\n" + new string('y', 12000);
        var parts = Translator.Split(text, 1000).ToList();
        Assert.Equal(text, string.Concat(parts));
        Assert.All(parts, p => Assert.InRange(p.Length, 1, 1000));
        Assert.Single(Translator.Split("kısa", 1000));
    }

    [Fact]
    public void Language_codes_match_the_service()
    {
        Assert.Equal("iw", Translator.ServiceCode("he"));
        Assert.Equal("tl", Translator.ServiceCode("fil"));
        Assert.Equal("no", Translator.ServiceCode("nb"));
        Assert.Equal("zh-CN", Translator.ServiceCode("zh-CN"));
        Assert.Equal("auto", Translator.ServiceCode(""));
        var targets = Translator.TargetOptions();
        Assert.True(targets.Length >= 99);
        Assert.Equal(targets.Length, targets.Select(o => o.Value).Distinct().Count());
        Assert.Equal("auto", Translator.SourceOptions()[0].Value);
    }

    [Fact]
    public void Translate_action_is_a_basic_keyboard_step()
    {
        var def = Catalog.Get("translate")!;
        Assert.False(def.Advanced);
        Assert.Contains(def.Fields, f => f.Key == "to" && f.Options!.Any(o => o.Value == f.Default));
        Assert.True(def.Fields.Single(f => f.Key == "text").Optional);
        var step = def.NewStep();
        step.Args["to"] = "de";
        Assert.Contains("Deutsch", def.Summary!(step));
    }

    /// <summary>Gerçek servisle dener: sadece TRIGGO_NET_TESTS=1 iken (normal test çalışmasında internete çıkılmaz).</summary>
    [Fact]
    public async Task Real_service_translates_when_enabled()
    {
        if (Environment.GetEnvironmentVariable("TRIGGO_NET_TESTS") != "1") return;
        var en = await Translator.TranslateAsync("Merhaba dünya, nasılsın?", "en");
        var de = await Translator.TranslateAsync("Good morning\nSee you tomorrow", "de", "en");
        _out.WriteLine(en);
        _out.WriteLine(de);
        Assert.Contains("hello", en, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Guten Morgen", de);
        Assert.Contains("\n", de);
    }
}
