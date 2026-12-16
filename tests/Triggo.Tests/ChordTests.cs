using System.Collections.Generic;
using System.Linq;
using Triggo.Core;
using Xunit;

namespace Triggo.Tests;

/// <summary>"Aynı anda basılan tuşlar" mantığı: gerçek klavyeye dokunmadan, olay olay sınanır.</summary>
public class ChordTests
{
    const int A = 0x41, E = 0x45, S = 0x53, D = 0x44, Q = 0x51, X = 0x58;
    const int Shift = 0x10, LCtrl = 0xA2, Ctrl = 0x11;

    static RawKey Dn(int vk) => new(vk, 0, false, false);
    static RawKey Up(int vk) => new(vk, 0, false, true);

    static ChordMatcher.Chord C(string tag, params int[] keys) => new() { Keys = keys.ToHashSet(), Tag = tag };

    static ChordMatcher M(params ChordMatcher.Chord[] chords) => new(chords);

    [Fact]
    public void TwoKeysTogetherFireAndAreSwallowed()
    {
        var m = M(C("ae", A, E));
        var r = m.KeyDown(Dn(A));
        Assert.True(r.Swallow);
        Assert.Empty(r.Fired);
        Assert.True(m.HasPending);

        r = m.KeyDown(Dn(E));
        Assert.True(r.Swallow);
        Assert.Equal(new object[] { "ae" }, r.Fired);
        Assert.False(m.HasPending);

        Assert.True(m.KeyDown(Dn(A)).Swallow); // basılı tutma tekrarı
        Assert.True(m.KeyUp(Up(A)).Swallow);
        Assert.True(m.KeyUp(Up(E)).Swallow);
        Assert.False(m.KeyDown(Dn(X)).Swallow); // sonra normal yazım
    }

    [Fact]
    public void OtherKeyReleasesTheHeldLetterInOrder()
    {
        var m = M(C("ae", A, E));
        m.KeyDown(Dn(A));
        var r = m.KeyDown(Dn(X));
        Assert.True(r.Swallow);
        Assert.Empty(r.Fired);
        Assert.Equal(new[] { Dn(A), Dn(X) }, r.Replay);
        Assert.False(m.KeyUp(Up(A)).Swallow);
        Assert.False(m.KeyUp(Up(X)).Swallow);
    }

    [Fact]
    public void QuickTapOfTheFirstKeyStillTypesIt()
    {
        var m = M(C("ae", A, E));
        m.KeyDown(Dn(A));
        var r = m.KeyUp(Up(A));
        Assert.True(r.Swallow);
        Assert.Equal(new[] { Dn(A), Up(A) }, r.Replay);
    }

    [Fact]
    public void TimeoutTypesTheHeldKey()
    {
        var m = M(C("ae", A, E));
        m.KeyDown(Dn(A));
        var r = m.Timeout();
        Assert.Equal(new[] { Dn(A) }, r.Replay);
        Assert.Empty(r.Fired);
        Assert.False(m.KeyDown(Dn(A)).Swallow); // tekrarlar artık normal
        Assert.False(m.KeyUp(Up(A)).Swallow);
    }

    [Fact]
    public void SingleLetterFiresImmediately()
    {
        var m = M(C("q", Q));
        var r = m.KeyDown(Dn(Q));
        Assert.True(r.Swallow);
        Assert.Equal(new object[] { "q" }, r.Fired);
        Assert.True(m.KeyUp(Up(Q)).Swallow);
        Assert.False(m.KeyDown(Dn(X)).Swallow);
    }

    [Fact]
    public void ExtraModifierMeansNoMatch()
    {
        // Shift + Q büyük Q yazmalı, "Q" makrosunu tetiklememeli
        var m = M(C("q", Q));
        Assert.False(m.KeyDown(Dn(0xA0)).Swallow);
        var r = m.KeyDown(Dn(Q));
        Assert.False(r.Swallow);
        Assert.Empty(r.Fired);
    }

    [Fact]
    public void ModifiersCanBePartOfTheCombo()
    {
        var m = M(C("cae", Ctrl, A, E));
        Assert.False(m.KeyDown(Dn(LCtrl)).Swallow); // Ctrl hiç tutulmaz
        Assert.True(m.KeyDown(Dn(A)).Swallow);
        var r = m.KeyDown(Dn(E));
        Assert.Equal(new object[] { "cae" }, r.Fired);
        // Ctrl'siz A + E bu kombinasyonu tetiklemez
        var m2 = M(C("cae", Ctrl, A, E));
        Assert.False(m2.KeyDown(Dn(A)).Swallow);
    }

    [Fact]
    public void ThreeOrMoreKeys()
    {
        var m = M(C("asd", A, S, D));
        Assert.True(m.KeyDown(Dn(A)).Swallow);
        Assert.True(m.KeyDown(Dn(S)).Swallow);
        var r = m.KeyDown(Dn(D));
        Assert.Equal(new object[] { "asd" }, r.Fired);
        Assert.Empty(r.Replay);
    }

    [Fact]
    public void ShortAndLongCombosOnTheSameKey()
    {
        // "A" tek başına da, "A + E" de tanımlı: hangisi olduğuna kısa bir bekleyişle karar verilir
        var m = M(C("a", A), C("ae", A, E));
        Assert.True(m.KeyDown(Dn(A)).Swallow);
        Assert.Equal(new object[] { "ae" }, m.KeyDown(Dn(E)).Fired);

        m = M(C("a", A), C("ae", A, E));
        m.KeyDown(Dn(A));
        Assert.Equal(new object[] { "a" }, m.Timeout().Fired);
        Assert.True(m.KeyUp(Up(A)).Swallow);

        m = M(C("a", A), C("ae", A, E));
        m.KeyDown(Dn(A));
        var r = m.KeyUp(Up(A));
        Assert.Equal(new object[] { "a" }, r.Fired);
        Assert.Empty(r.Replay);
    }

    [Fact]
    public void PassThroughNeverBlocksTyping()
    {
        var m = M(new ChordMatcher.Chord { Keys = new HashSet<int> { A, E }, Tag = "ae", PassThrough = true });
        Assert.False(m.KeyDown(Dn(A)).Swallow);
        var r = m.KeyDown(Dn(E));
        Assert.False(r.Swallow);
        Assert.Equal(new object[] { "ae" }, r.Fired);
    }

    [Fact]
    public void InactiveCombosLetKeysThrough()
    {
        var m = new ChordMatcher(new[] { C("ae", A, E) }, _ => false); // ör. koşul: başka uygulama öndeyken
        Assert.False(m.KeyDown(Dn(A)).Swallow);
        Assert.False(m.KeyDown(Dn(E)).Swallow);
    }

    [Fact]
    public void MissedKeyReleaseDoesNotBlockForever()
    {
        long now = 0;
        var m = new ChordMatcher(new[] { C("q", Q), C("x", X) }) { Now = () => now };
        Assert.Equal(new object[] { "q" }, m.KeyDown(Dn(Q)).Fired);
        // Q'nun bırakılışı hiç gelmedi (ör. kilit ekranı araya girdi)
        now += 5000;
        Assert.Equal(new object[] { "x" }, m.KeyDown(Dn(X)).Fired);
    }

    [Fact]
    public void ResetReturnsHeldKeys()
    {
        var m = M(C("ae", A, E));
        m.KeyDown(Dn(A));
        Assert.Equal(new[] { Dn(A) }, m.Reset());
        Assert.False(m.HasPending);
    }

    [Theory]
    [InlineData("A + E", new[] { 0x41, 0x45 })]
    [InlineData("a+e", new[] { 0x41, 0x45 })]
    [InlineData("Q", new[] { 0x51 })]
    [InlineData("A + S + D + F", new[] { 0x41, 0x53, 0x44, 0x46 })]
    [InlineData("Ctrl + Shift + K", new[] { 0x11, 0x10, 0x4B })]
    [InlineData("F9", new[] { 0x78 })]
    public void ParsesKeyLists(string combo, int[] expected) => Assert.Equal(expected, InputSim.ParseKeys(combo));

    [Fact]
    public void UnknownKeyInListGivesEmpty() => Assert.Empty(InputSim.ParseKeys("A + Blah"));

    [Fact]
    public void CountsMainKeys()
    {
        Assert.Equal(0, InputSim.MainKeyCount(InputSim.ParseKeys("Ctrl + Shift")));
        Assert.Equal(2, InputSim.MainKeyCount(InputSim.ParseKeys("Ctrl + A + E")));
    }
}
