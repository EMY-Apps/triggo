using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Triggo.Native;

/// <summary>
/// Mikrofondan 16 kHz, 16 bit, mono ses okur (Windows waveIn API'si, ek kütüphane yok).
/// Ses yalnızca bellekte işlenir; hiçbir yere yazılmaz ya da gönderilmez.
/// </summary>
public sealed class WaveIn : IDisposable
{
    public const int Rate = 16000;

    [StructLayout(LayoutKind.Sequential)]
    struct WAVEFORMATEX
    {
        public ushort wFormatTag, nChannels;
        public uint nSamplesPerSec, nAvgBytesPerSec;
        public ushort nBlockAlign, wBitsPerSample, cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WAVEHDR
    {
        public IntPtr lpData;
        public uint dwBufferLength, dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags, dwLoops;
        public IntPtr lpNext, reserved;
    }

    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, uint device, ref WAVEFORMATEX fmt, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr hdr, uint size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);
    [DllImport("winmm.dll")] static extern uint waveInGetNumDevs();

    const uint WAVE_MAPPER = 0xFFFFFFFF, CALLBACK_EVENT = 0x50000, WHDR_DONE = 1;
    static readonly uint HdrSize = (uint)Marshal.SizeOf<WAVEHDR>();

    readonly IntPtr _h;
    readonly IntPtr[] _hdrs;
    readonly AutoResetEvent _evt = new(false);
    int _next;
    bool _disposed;

    /// <summary>Bir okumada gelen bayt sayısı.</summary>
    public int ChunkBytes { get; }

    public static bool HasDevice => waveInGetNumDevs() > 0;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct WAVEINCAPS
    {
        public ushort wMid, wPid;
        public uint vDriverVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szPname;
        public uint dwFormats;
        public ushort wChannels, wReserved1;
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode, EntryPoint = "waveInGetDevCapsW")]
    static extern int waveInGetDevCaps(UIntPtr id, ref WAVEINCAPS caps, int size);

    /// <summary>Takılı mikrofonların adları (Windows en fazla 31 harf verir).</summary>
    public static List<string> Devices()
    {
        var list = new List<string>();
        var n = waveInGetNumDevs();
        for (var i = 0; i < n; i++)
        {
            var caps = new WAVEINCAPS();
            list.Add(waveInGetDevCaps((UIntPtr)i, ref caps, Marshal.SizeOf<WAVEINCAPS>()) == 0 ? caps.szPname : $"#{i + 1}");
        }
        return list;
    }

    /// <summary>Adı verilen mikrofonun numarası; boşsa ya da artık takılı değilse -1 (varsayılan).</summary>
    public static int Find(string? name) => string.IsNullOrEmpty(name) ? -1 : Devices().IndexOf(name);

    /// <param name="device">waveIn aygıt numarası; -1 = Windows'un varsayılan mikrofonu.</param>
    public WaveIn(int device = -1, int chunkMs = 100, int buffers = 6)
    {
        var fmt = new WAVEFORMATEX { wFormatTag = 1, nChannels = 1, nSamplesPerSec = Rate, wBitsPerSample = 16, nBlockAlign = 2, nAvgBytesPerSec = Rate * 2 };
        var r = waveInOpen(out _h, device < 0 ? WAVE_MAPPER : (uint)device, ref fmt, _evt.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, CALLBACK_EVENT);
        if (r != 0) throw new InvalidOperationException($"Mikrofon açılamadı (kod {r})");
        ChunkBytes = Rate * 2 * chunkMs / 1000;
        _hdrs = new IntPtr[buffers];
        for (var i = 0; i < buffers; i++)
        {
            var hdr = new WAVEHDR { lpData = Marshal.AllocHGlobal(ChunkBytes), dwBufferLength = (uint)ChunkBytes };
            _hdrs[i] = Marshal.AllocHGlobal((int)HdrSize);
            Marshal.StructureToPtr(hdr, _hdrs[i], false);
            waveInPrepareHeader(_h, _hdrs[i], HdrSize);
            waveInAddBuffer(_h, _hdrs[i], HdrSize);
        }
        waveInStart(_h);
    }

    /// <summary>Sıradaki dolu parçayı <paramref name="dest"/>'e kopyalar. Süre dolarsa 0 döner.</summary>
    public int Read(byte[] dest, int timeoutMs)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (!_disposed)
        {
            var ptr = _hdrs[_next];
            var hdr = Marshal.PtrToStructure<WAVEHDR>(ptr);
            if ((hdr.dwFlags & WHDR_DONE) != 0)
            {
                var n = (int)Math.Min(hdr.dwBytesRecorded, (uint)dest.Length);
                Marshal.Copy(hdr.lpData, dest, 0, n);
                // "Doldu" işaretini temizleyip parçayı tekrar kuyruğa koy; yoksa aynı parça yeniden okunabilir
                hdr.dwFlags &= ~WHDR_DONE;
                hdr.dwBytesRecorded = 0;
                Marshal.StructureToPtr(hdr, ptr, false);
                waveInAddBuffer(_h, ptr, HdrSize);
                _next = (_next + 1) % _hdrs.Length;
                return n;
            }
            var left = until - Environment.TickCount64;
            if (left <= 0 || !_evt.WaitOne((int)left)) return 0;
        }
        return 0;
    }

    /// <summary>Parçanın ses yüksekliği (RMS, 0–32768).</summary>
    public static double Level(byte[] buf, int n)
    {
        double sum = 0;
        var count = n / 2;
        for (var i = 0; i < count; i++)
        {
            var v = (short)(buf[2 * i] | (buf[2 * i + 1] << 8));
            sum += (double)v * v;
        }
        return count == 0 ? 0 : Math.Sqrt(sum / count);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        waveInReset(_h);
        foreach (var ptr in _hdrs)
        {
            waveInUnprepareHeader(_h, ptr, HdrSize);
            var hdr = Marshal.PtrToStructure<WAVEHDR>(ptr);
            Marshal.FreeHGlobal(hdr.lpData);
            Marshal.FreeHGlobal(ptr);
        }
        waveInClose(_h);
        _evt.Dispose();
    }
}
