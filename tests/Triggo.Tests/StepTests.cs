using System.Collections.Generic;
using System.Linq;
using Triggo.Core;
using Xunit;

namespace Triggo.Tests;

public class StepTests
{
    [Theory]
    [InlineData("upper", "merhaba dünya", "MERHABA DÜNYA")]
    [InlineData("lower", "MERHABA DÜNYA", "merhaba dünya")]
    [InlineData("title", "merhaba DÜNYA", "Merhaba Dünya")]
    [InlineData("sentence", "MERHABA. NASILSIN? İYİYİM", "Merhaba. Nasılsın? İyiyim")]
    [InlineData("trim", "  çok    boşluk  \n  var\t\tburada ", "çok boşluk\nvar burada")]
    [InlineData("sort", "muz\nelma\n\nkiraz", "elma\nkiraz\nmuz")]
    public void TransformsText(string cmd, string input, string expected)
    {
        var old = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
        try { Assert.Equal(expected, Engine.Transform(input, cmd)); }
        finally { System.Globalization.CultureInfo.CurrentCulture = old; }
    }

    [Fact]
    public void KeepsWindowsLineEndings() => Assert.Equal("a\r\nb", Engine.Transform("b\r\na", "sort"));

    [Fact]
    public void ExpandsTriggerVariables()
    {
        var vars = new Dictionary<string, string> { ["surucu"] = @"E:\", ["drive"] = @"E:\" };
        Assert.Equal(@"E:\yedek", Engine.Expand("{surucu}yedek", vars));
        Assert.Equal(@"E:\yedek", Engine.Expand("{DRIVE}yedek", vars));
        Assert.Equal("{dosya}", Engine.Expand("{dosya}", vars)); // bilinmeyen değişken olduğu gibi kalır
    }

    [Fact]
    public void ChoiceDefaultsAreValidOptions()
    {
        foreach (var d in Catalog.All)
            foreach (var f in d.Fields.Where(f => f.Type == FT.Choice))
                Assert.Contains(f.Default, f.Options!.Select(o => o.Value));
    }

    [Fact]
    public void SummariesNeverThrow()
    {
        foreach (var d in Catalog.All)
        {
            var empty = new Step { Kind = d.Kind };
            Assert.NotNull(d.Summary(empty));
            Assert.NotNull(d.Summary(d.NewStep()));
        }
    }

    [Fact]
    public void PickerGroupsAreContiguous()
    {
        // Seçicide her grup tek parça görünmeli (aynı başlık iki kez çıkmasın)
        foreach (var cat in new[] { Cat.Trigger, Cat.Condition, Cat.Action })
        {
            var seen = new List<string>();
            foreach (var g in Catalog.Of(cat).Select(d => d.Group))
                if (seen.Count == 0 || seen[^1] != g)
                {
                    Assert.DoesNotContain(g, seen);
                    seen.Add(g);
                }
        }
    }

    [Fact]
    public void FreeHotkeyTemplatesParse()
    {
        foreach (var t in Templates.All)
        {
            var m = t.Make();
            if (m.Trigger!.Kind == "hotkey")
                Assert.True(InputSim.MainKeyCount(InputSim.ParseKeys(m.Trigger.Get("keys"))) > 0, m.Name);
        }
    }
}
