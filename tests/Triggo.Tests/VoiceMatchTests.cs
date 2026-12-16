using System.Collections.Generic;
using Triggo.Core;
using Xunit;

namespace Triggo.Tests;

/// <summary>Sesli komut eşleştirme: farklı söyleyişler anlaşılmalı, ilgisiz konuşma ve zıt anlamlar asla çalışmamalı.</summary>
public class VoiceMatchTests
{
    static readonly VoiceMatch.Cmd[] Tr =
    {
        new("siteye gir", "siteye gir"),
        new("bluetooth aç", "bluetooth aç"),
        new("bluetooth kapat", "bluetooth kapat"),
        new("sesi kıs", "sesi kıs"),
    };

    static string? Say(string said, bool flexible = true, VoiceMatch.Cmd[]? cmds = null, string lang = "tr") =>
        VoiceMatch.Decide(said, 0.9, "", 0, cmds ?? Tr, lang, flexible).Match;

    [Theory]
    [InlineData("siteye gir", "siteye gir")]
    [InlineData("Siteye gir!", "siteye gir")]
    [InlineData("siteyi aç", "siteye gir")]
    [InlineData("lütfen siteye girer misin", "siteye gir")]
    [InlineData("şu siteye bir girsene", "siteye gir")]
    [InlineData("sitesine git", "siteye gir")]
    [InlineData("bluetooth'u açar mısın", "bluetooth aç")]
    [InlineData("bluetooth'u kapatır mısın", "bluetooth kapat")]
    [InlineData("bluetooth'u durdur", "bluetooth kapat")]
    [InlineData("sesi azalt", "sesi kıs")]
    [InlineData("sesi biraz kısar mısın", "sesi kıs")]
    public void Different_wordings_of_the_same_request_match(string said, string expected) =>
        Assert.Equal(expected, Say(said));

    [Theory]
    [InlineData("bugün hava çok güzel")]
    [InlineData("bluetooth")]                                         // yarım komut
    [InlineData("siteye bak")]                                        // başka bir istek
    [InlineData("dün akşam siteye girdim ve çok güzel ürünler gördüm")] // komut kelimeleri geçen uzun konuşma
    [InlineData("")]
    public void Unrelated_or_partial_speech_never_matches(string said) => Assert.Null(Say(said));

    [Fact]
    public void Opposites_never_match()
    {
        var onlyOn = new[] { new VoiceMatch.Cmd("bluetooth aç", "bluetooth aç"), new VoiceMatch.Cmd("ışıkları kapat", "ışıkları kapat") };
        Assert.Null(Say("bluetooth kapat", cmds: onlyOn));
        Assert.Null(Say("bluetooth'u kapatır mısın", cmds: onlyOn));
        Assert.Null(Say("ışıkları aç", cmds: onlyOn));
        Assert.Equal(0, VoiceMatch.Similarity("sesi artır", "sesi kıs", "tr"));
        // Komutun kendisi iki anlamı da içeriyorsa çelişki yok
        Assert.False(VoiceMatch.Contradicts("ışıkları aç", "ışıkları aç kapa", "tr"));
    }

    [Fact]
    public void Command_recognizer_must_agree_with_what_was_really_said()
    {
        // Komut tanıyıcısı her şeyi bir komuta benzetir; gerçekte başka bir şey söylendiyse çalışmamalı
        Assert.Null(VoiceMatch.Decide("bugün hava çok güzel", 0.9, "siteye gir", 0.8, Tr, "tr", true).Match);
        Assert.Null(VoiceMatch.Decide("bluetooth kapat", 0.9, "bluetooth aç", 0.9, new[] { Tr[1] }, "tr", true).Match);
        // İkisi anlaşırsa çalışır (esnek kapalıyken de)
        Assert.Equal("siteye gir", VoiceMatch.Decide("siteye gir", 0.8, "siteye gir", 0.8, Tr, "tr", false).Match);
        Assert.Equal("siteye gir", VoiceMatch.Decide("site ye gir", 0.6, "siteye gir", 0.7, Tr, "tr", false).Match);
        // Serbest tanıyıcı hiçbir şey anlamadıysa: komut tanıyıcısı çok eminse çalışır, değilse çalışmaz
        Assert.Equal("sesi kıs", VoiceMatch.Decide("", 0, "sesi kıs", 0.9, Tr, "tr", true).Match);
        Assert.Null(VoiceMatch.Decide("", 0, "sesi kıs", 0.5, Tr, "tr", true).Match);
        // Kısık söylenen kısa komut: serbest tanıyıcı emin olmadan yanlış duyar, komut tanıyıcısı çok eminse çalışır
        Assert.Equal("sesi kıs", VoiceMatch.Decide("sekiz", 0.57, "sesi kıs", 1.0, Tr, "tr", true).Match);
        // ama serbest tanıyıcı başka bir şeyi net duyduysa çalışmaz
        Assert.Null(VoiceMatch.Decide("sekiz", 0.95, "sesi kıs", 1.0, Tr, "tr", true).Match);
        Assert.Null(VoiceMatch.Decide("bugün hava çok güzel", 0.5, "sesi kıs", 1.0, Tr, "tr", true).Match);
        Assert.Null(VoiceMatch.Decide("bluetooth kapat", 0.5, "bluetooth aç", 1.0, new[] { Tr[1] }, "tr", true).Match);
        // Serbest tanıyıcı emin değilse esnek eşleşme çalışmaz
        Assert.Null(VoiceMatch.Decide("siteyi aç", 0.2, "", 0, Tr, "tr", true).Match);
    }

    [Fact]
    public void Command_recognizer_hears_other_wordings_too()
    {
        // Serbest tanıyıcı yanlış ve emin olmadan duydu ("sizi yaz"); komut tanıyıcısı "siteyi aç" dedi
        Assert.Equal("siteye gir", VoiceMatch.Decide("sizi yaz", 0.61, "siteyi aç", 0.95, Tr, "tr", true).Match);
        // Esnek kapalıyken farklı söyleyiş çalışmaz
        Assert.Null(VoiceMatch.Decide("sizi yaz", 0.61, "siteyi aç", 0.95, Tr, "tr", false).Match);
        // Serbest tanıyıcı başka bir şeyi net duyduysa çalışmaz
        Assert.Null(VoiceMatch.Decide("sizi yazdım", 0.92, "siteyi aç", 0.95, Tr, "tr", true).Match);
    }

    [Fact]
    public void Expanded_vocabulary_has_synonyms_and_word_forms()
    {
        var vocab = new HashSet<string> { "siteye", "siteyi", "sitesine", "site", "gir", "git", "aç", "başlat", "kapat", "lütfen", "sitem" };
        var g = VoiceMatch.Expand(new[] { "siteye gir" }, vocab, "tr");
        Assert.Equal("siteye gir", g[0]);
        Assert.Contains("siteye aç", g);
        Assert.Contains("siteye git", g);
        Assert.Contains("siteyi gir", g);
        Assert.Contains("sitesine gir", g);
        Assert.Contains("lütfen", g);
        Assert.DoesNotContain("siteye kapat", g); // zıt anlam eklenmez
    }

    [Fact]
    public void Exact_only_mode_needs_the_written_phrase()
    {
        Assert.Null(Say("siteyi aç", flexible: false));
        Assert.Equal("siteye gir", Say("siteye gir", flexible: false)); // tam kendisi duyuldu
    }

    [Fact]
    public void Ambiguous_speech_runs_nothing_but_an_exact_command_wins()
    {
        var two = new[] { new VoiceMatch.Cmd("sesi aç", "sesi aç"), new VoiceMatch.Cmd("sesi başlat", "sesi başlat") };
        Assert.Null(Say("sesi çalıştır", cmds: two));       // ikisine de aynı benziyor
        Assert.Equal("sesi aç", Say("sesi aç", cmds: two)); // tam kendisi söylendi
    }

    [Fact]
    public void Works_in_english_and_without_spaces()
    {
        var en = new[] { new VoiceMatch.Cmd("open the website", "open the website"), new VoiceMatch.Cmd("close the website", "close the website") };
        Assert.Equal("open the website", Say("please open website", cmds: en, lang: "en"));
        Assert.Equal("close the website", Say("could you close the website", cmds: en, lang: "en"));
        Assert.Null(Say("website", cmds: en, lang: "en"));
        Assert.Null(Say("the weather is nice today", cmds: en, lang: "en"));

        var zh = new[] { new VoiceMatch.Cmd("打开 网站", "打开 网站") };
        Assert.Equal("打开 网站", Say("打开网站", cmds: zh, lang: "zh"));
        Assert.Null(Say("今天天气很好", cmds: zh, lang: "zh"));
    }

    [Theory]
    [InlineData("siteye", "siteyi", true)]
    [InlineData("site", "sitesine", true)]
    [InlineData("kapat", "kapatır", true)]
    [InlineData("aç", "başlat", true)]
    [InlineData("aç", "kapat", false)]
    [InlineData("site", "bak", false)]
    public void Word_roots_match_across_suffixes(string a, string b, bool same) =>
        Assert.Equal(same, VoiceMatch.WordSimilarity(a, b, "tr") >= 0.8);
}
