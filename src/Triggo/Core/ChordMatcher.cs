using System;
using System.Collections.Generic;
using System.Linq;

namespace Triggo.Core;

/// <summary>Tutulan ya da tekrar gönderilecek bir tuş olayı (hook'tan gelen ham bilgiyle).</summary>
public readonly record struct RawKey(int Vk, uint Scan, bool Extended, bool Up);

/// <summary>
/// "Aynı anda basılan tuşlar" tetikleyicisinin karar mantığı. Klavyeye dokunmaz;
/// her tuş olayı için ne yapılacağını söyler (bu yüzden test edilebilir).
///
/// Örnek: "A + E" tanımlıysa A'ya basınca A hemen yazılmaz, kısa bir süre tutulur.
///  - Bu sürede E de basılırsa makro çalışır, ikisi de yutulur.
///  - Basılmazsa (ya da başka bir tuş gelirse) A geri gönderilir, normal yazılır.
/// Ctrl / Alt / Shift / Win hiçbir zaman tutulmaz; kombinasyonun parçası olabilirler.
/// </summary>
public sealed class ChordMatcher
{
    public sealed class Chord
    {
        public HashSet<int> Keys { get; init; } = new();
        public object Tag { get; init; } = new();
        /// <summary>Tuşlar yutulmasın, normal işlevini de yapsın.</summary>
        public bool PassThrough { get; init; }
    }

    public sealed class Result
    {
        public bool Swallow;
        /// <summary>Şu anki olay yutulduktan sonra sırayla gönderilecek tuşlar.</summary>
        public readonly List<RawKey> Replay = new();
        public readonly List<object> Fired = new();
    }

    readonly List<Chord> _chords;
    readonly Func<object, bool> _isActive;
    readonly HashSet<int> _chordKeys;

    readonly Dictionary<int, long> _down = new(); // tuş → en son görüldüğü an
    readonly List<RawKey> _held = new();
    readonly HashSet<int> _consumed = new();
    Chord? _pendingFire;

    /// <summary>Tutulan tuş varsa, bu kadar süre içinde karar verilmezse Timeout() çağrılmalı.</summary>
    public int WindowMs { get; init; } = 200;
    /// <summary>Saat (testlerde değiştirilebilir).</summary>
    public Func<long> Now { get; init; } = () => Environment.TickCount64;
    public bool HasPending => _held.Count > 0;

    public ChordMatcher(IEnumerable<Chord> chords, Func<object, bool>? isActive = null)
    {
        _chords = chords.Where(c => c.Keys.Any(k => !InputSim.IsModifier(k))).ToList();
        _isActive = isActive ?? (_ => true);
        _chordKeys = _chords.SelectMany(c => c.Keys).Where(k => !InputSim.IsModifier(k)).ToHashSet();
    }

    public bool IsEmpty => _chords.Count == 0;

    /// <summary>Sol/sağ Ctrl → Ctrl gibi: kombinasyonlar genel tuşlarla tanımlanır.</summary>
    public static int Norm(int vk) => vk switch
    {
        0xA0 or 0xA1 => InputSim.VK_SHIFT,
        0xA2 or 0xA3 => InputSim.VK_CONTROL,
        0xA4 or 0xA5 => InputSim.VK_MENU,
        InputSim.VK_RWIN => InputSim.VK_LWIN,
        _ => vk,
    };

    public Result KeyDown(RawKey key)
    {
        var r = new Result();
        var n = Norm(key.Vk);
        var now = Now();

        if (_down.ContainsKey(n)) // basılı tutunca gelen tekrar
        {
            _down[n] = now;
            r.Swallow = _consumed.Contains(n) || _held.Any(h => Norm(h.Vk) == n);
            return r;
        }
        // Bırakılışını kaçırdığımız tuşlar (ör. kilit ekranı araya girdi) sonsuza dek "basılı" kalmasın:
        // basılı tutulan tuş sürekli tekrar gönderir, uzun süredir sesi çıkmayan tuş bırakılmıştır.
        foreach (var stale in _down.Where(d => now - d.Value > 1500).Select(d => d.Key).ToList())
        {
            _down.Remove(stale);
            _consumed.Remove(stale);
        }
        _down[n] = now;

        if (InputSim.IsModifier(n))
        {
            // Tutulan harf varken Ctrl gibi bir tuş gelirse sırayı bozmamak için hepsini bırak
            if (_held.Count > 0) { FirePendingOrFlush(r, key); }
            return r;
        }

        // Kombinasyonlarda hiç geçmeyen tuş: koşulları hiç kontrol etmeden geçir (hızlı yol)
        if (!_chordKeys.Contains(n) && _held.Count == 0) return r;

        var down = _down.Keys.ToHashSet();
        // Ctrl / Alt / Shift / Win içeren kombinasyonlarda bu tuşlar önce basılmış olmalı;
        // yoksa düz "A" yazarken "Ctrl + A + E" yüzünden harf bekletilirdi.
        var active = _chords.Where(c => c.Keys.IsSupersetOf(down)
                                        && c.Keys.Where(InputSim.IsModifier).All(down.Contains)
                                        && _isActive(c.Tag)).ToList();
        var exact = active.FirstOrDefault(c => c.Keys.SetEquals(down));
        var longer = active.Any(c => !c.PassThrough && c.Keys.Count > down.Count);

        if (exact != null && !(longer && !exact.PassThrough))
        {
            r.Fired.Add(exact.Tag);
            if (exact.PassThrough)
            {
                if (_held.Count > 0) Flush(r, key);
                return r;
            }
            Consume(exact);
            _held.Clear();
            _pendingFire = null;
            r.Swallow = true;
            return r;
        }

        if (longer) // daha uzun bir kombinasyonun başı olabilir: bekle
        {
            _held.Add(key);
            if (exact != null) _pendingFire = exact; // süre dolarsa bu çalışır
            r.Swallow = true;
            return r;
        }

        if (_held.Count > 0) FirePendingOrFlush(r, key);
        return r;
    }

    public Result KeyUp(RawKey key)
    {
        var r = new Result();
        var n = Norm(key.Vk);
        _down.Remove(n);

        if (_consumed.Remove(n)) { r.Swallow = true; return r; }

        if (_held.Any(h => Norm(h.Vk) == n))
        {
            if (_pendingFire != null)
            {
                r.Fired.Add(_pendingFire.Tag);
                Consume(_pendingFire);
                _consumed.Remove(n); // bu tuş zaten bırakıldı
                _held.Clear();
                _pendingFire = null;
                r.Swallow = true;
            }
            else Flush(r, key);
            return r;
        }
        return r;
    }

    /// <summary>Bekleme süresi doldu: ya bekleyen kombinasyonu çalıştır ya da tutulan tuşları yaz.</summary>
    public Result Timeout()
    {
        var r = new Result();
        if (_pendingFire != null)
        {
            r.Fired.Add(_pendingFire.Tag);
            Consume(_pendingFire);
            _pendingFire = null;
        }
        else r.Replay.AddRange(_held);
        _held.Clear();
        return r;
    }

    /// <summary>Dinleme kapanırken tutulan tuşları kaybetme.</summary>
    public List<RawKey> Reset()
    {
        var pending = _pendingFire == null ? new List<RawKey>(_held) : new List<RawKey>();
        _held.Clear();
        _down.Clear();
        _consumed.Clear();
        _pendingFire = null;
        return pending;
    }

    void FirePendingOrFlush(Result r, RawKey current)
    {
        if (_pendingFire != null)
        {
            // "A" tek başına tanımlı ve "A + E" bekleniyordu ama başka tuş geldi: A'yı çalıştır, yeni tuş normal gitsin
            r.Fired.Add(_pendingFire.Tag);
            Consume(_pendingFire);
            _pendingFire = null;
            _held.Clear();
            return;
        }
        Flush(r, current);
    }

    /// <summary>Tutulan tuşları ve şu anki olayı, doğru sırayla yeniden gönder.</summary>
    void Flush(Result r, RawKey current)
    {
        r.Swallow = true;
        r.Replay.AddRange(_held);
        r.Replay.Add(current);
        _held.Clear();
        _pendingFire = null;
    }

    /// <summary>Kombinasyonun hâlâ basılı harflerinin bırakılması (ve tekrarları) yutulsun.</summary>
    void Consume(Chord c)
    {
        foreach (var k in c.Keys)
            if (!InputSim.IsModifier(k) && _down.ContainsKey(k)) _consumed.Add(k);
    }
}
