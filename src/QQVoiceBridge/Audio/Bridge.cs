using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace QQVoiceBridge.Audio;

/// <summary>简单环形缓冲（48k 立体声 float）。</summary>
internal sealed class RingBuffer
{
    private readonly float[] _buf;
    private readonly object _lock = new();
    private int _read;
    private int _count;

    public RingBuffer(int frames)
    {
        if (frames < 256) frames = 256;
        _buf = new float[frames * 2];
    }

    public int Frames
    {
        get { lock (_lock) return _count; }
    }

    public void Clear()
    {
        lock (_lock) { _read = 0; _count = 0; }
    }

    public void Write(float[] src, int frames)
    {
        if (frames <= 0) return;
        int cap = _buf.Length / 2;
        if (frames > cap) frames = cap;

        lock (_lock)
        {
            // 空间不足时丢弃最旧的数据，保证延迟不会无限增长
            int overflow = _count + frames - cap;
            if (overflow > 0)
            {
                _read = (_read + overflow) % cap;
                _count -= overflow;
            }
            int write = (_read + _count) % cap;
            int first = Math.Min(frames, cap - write);
            Array.Copy(src, 0, _buf, write * 2, first * 2);
            if (first < frames)
                Array.Copy(src, first * 2, _buf, 0, (frames - first) * 2);
            _count += frames;
        }
    }

    public int Read(float[] dst, int frames)
    {
        lock (_lock)
        {
            int n = Math.Min(frames, _count);
            if (n <= 0) return 0;
            int cap = _buf.Length / 2;
            int first = Math.Min(n, cap - _read);
            Array.Copy(_buf, _read * 2, dst, 0, first * 2);
            if (first < n)
                Array.Copy(_buf, 0, dst, first * 2, (n - first) * 2);
            _read = (_read + n) % cap;
            _count -= n;
            return n;
        }
    }
}

internal sealed class BridgeOptions
{
    public string SourceId = "";
    public bool SourceIsLoopback;
    public string TargetId;      // null / 空 = 不转接
    public string MonitorId;     // null / 空 = 不监听
    public float Gain = 1f;
    public int RingMs = 400;
}

/// <summary>把采集到的变声音频推到目标播放设备（或仅监听 / 仅电平显示）。</summary>
internal sealed class Bridge : IDisposable
{
    private CaptureStream _cap;
    private RenderStream _out;
    private RenderStream _mon;
    private RingBuffer _ringOut;
    private RingBuffer _ringMon;
    private BridgeOptions _opt;

    private readonly object _recLock = new();
    private MemoryStream _recBuf;
    private bool _recording;
    private int _recLimitFrames = Pcm.Rate * 120;

    private float _srcPeak, _dstPeak;

    public bool Running { get; private set; }
    public string SourceDescription { get; private set; } = "";
    public string TargetDescription { get; private set; } = "";
    public float SourcePeak => Volatile.Read(ref _srcPeak);
    public float TargetPeak => Volatile.Read(ref _dstPeak);
    public long Underruns => _out?.Underruns ?? 0;
    public bool IsRecording => _recording;
    public event Action<string> Log;

    public void Start(BridgeOptions opt)
    {
        Stop();
        _opt = opt;
        float gain = opt.Gain <= 0 ? 1f : opt.Gain;

        // 1) 采集端
        _cap = new CaptureStream(opt.SourceId, opt.SourceIsLoopback);
        SourceDescription = $"{deviceName(opt.SourceId)} ({(opt.SourceIsLoopback ? "环回采集" : "录音设备")})";
        _cap.OnSamples = OnSamples;

        // 2) 主输出
        if (!string.IsNullOrEmpty(opt.TargetId))
        {
            _ringOut = new RingBuffer(Pcm.Rate * opt.RingMs / 1000);
            _out = new RenderStream(opt.TargetId);
            _out.Pull = (dst, max) => PullFrom(_ringOut, dst, max, gain);
            TargetDescription = deviceName(opt.TargetId);
        }

        // 3) 监听输出
        if (!string.IsNullOrEmpty(opt.MonitorId))
        {
            _ringMon = new RingBuffer(Pcm.Rate * opt.RingMs / 1000);
            _mon = new RenderStream(opt.MonitorId);
            _mon.Pull = (dst, max) => PullFrom(_ringMon, dst, max, gain);
        }

        _out?.Start();
        _mon?.Start();
        _cap.Start();
        Running = true;

        Log?.Invoke("已开始：" + SourceDescription +
                    (TargetDescription.Length > 0 ? " → " + TargetDescription : "（不转接，仅监测电平/监听）"));
    }

    private static string deviceName(string id)
    {
        try
        {
            foreach (var d in Devices.List(EDataFlow.Render, true))
                if (d.Id == id) return d.Display;
            foreach (var d in Devices.List(EDataFlow.Capture, true))
                if (d.Id == id) return d.Display;
        }
        catch { }
        return id;
    }

    private void OnSamples(float[] pipe, int frames)
    {
        float peak = 0;
        int n = frames * 2;
        for (int i = 0; i < n; i++)
        {
            float v = pipe[i] < 0 ? -pipe[i] : pipe[i];
            if (v > peak) peak = v;
        }
        float old = _srcPeak;
        Volatile.Write(ref _srcPeak, peak > old ? peak : old * 0.6f);

        _ringOut?.Write(pipe, frames);
        _ringMon?.Write(pipe, frames);

        if (_recording)
        {
            lock (_recLock)
            {
                if (_recBuf.Length / 8 < _recLimitFrames)
                {
                    var bytes = new byte[frames * 2 * 4];
                    Buffer.BlockCopy(pipe, 0, bytes, 0, frames * 2 * 4);
                    _recBuf.Write(bytes, 0, bytes.Length);
                }
            }
        }
    }

    private int PullFrom(RingBuffer ring, float[] dst, int max, float gain)
    {
        int got = ring.Read(dst, max);
        if (got < max) Array.Clear(dst, got * 2, (max - got) * 2);

        if (got > 0)
        {
            float peak = 0;
            if (Math.Abs(gain - 1f) > 0.001f)
            {
                for (int i = 0; i < got * 2; i++)
                {
                    float v = dst[i] * gain;
                    if (v > 1f) v = 1f;
                    else if (v < -1f) v = -1f;
                    dst[i] = v;
                }
            }
            for (int i = 0; i < got * 2; i++)
            {
                float v = dst[i] < 0 ? -dst[i] : dst[i];
                if (v > peak) peak = v;
            }
            float old = _dstPeak;
            Volatile.Write(ref _dstPeak, peak > old ? peak : old * 0.6f);
        }
        return got;
    }

    // ---------------- 录音（自检 / 保存 WAV） ----------------
    public void StartRecording(int maxSeconds = 300)
    {
        lock (_recLock)
        {
            _recBuf?.Dispose();
            _recBuf = new MemoryStream();
            _recLimitFrames = Pcm.Rate * maxSeconds;
            _recording = true;
        }
    }

    /// <summary>停止录音，返回 16bit PCM 立体声 WAV 字节。</summary>
    public byte[] StopRecording()
    {
        byte[] raw;
        lock (_recLock)
        {
            _recording = false;
            raw = _recBuf?.ToArray() ?? Array.Empty<byte>();
        }
        int frames = raw.Length / 8;
        var floats = new float[frames * 2];
        Buffer.BlockCopy(raw, 0, floats, 0, frames * 2 * 4);
        return WavFile.Build16(floats, Pcm.Rate, 2);
    }

    public int RecordedSeconds
    {
        get { lock (_recLock) return (int)((_recBuf?.Length ?? 0) / 8 / Pcm.Rate); }
    }

    public void Stop()
    {
        Running = false;
        try { _cap?.Dispose(); } catch { }
        try { _out?.Dispose(); } catch { }
        try { _mon?.Dispose(); } catch { }
        _cap = null; _out = null; _mon = null;
        _ringOut = null; _ringMon = null;
        Volatile.Write(ref _srcPeak, 0);
        Volatile.Write(ref _dstPeak, 0);
    }

    public void Dispose() => Stop();
}

internal static class WavFile
{
    public static byte[] Build16(float[] interleaved, int rate, int channels)
    {
        int frames = interleaved.Length / channels;
        int dataBytes = frames * channels * 2;
        using var ms = new MemoryStream(44 + dataBytes);
        using var w = new BinaryWriter(ms);

        w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
        w.Write(36 + dataBytes);
        w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
        w.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
        w.Write(16);
        w.Write((ushort)1);
        w.Write((ushort)channels);
        w.Write(rate);
        w.Write(rate * channels * 2);
        w.Write((ushort)(channels * 2));
        w.Write((ushort)16);
        w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
        w.Write(dataBytes);

        for (int i = 0; i < frames * channels; i++)
        {
            float v = interleaved[i];
            int s = (int)(v * 32767f);
            if (s > 32767) s = 32767;
            if (s < -32768) s = -32768;
            w.Write((short)s);
        }
        w.Flush();
        return ms.ToArray();
    }

    public static float PeakOf(float[] interleaved)
    {
        float p = 0;
        for (int i = 0; i < interleaved.Length; i++)
        {
            float v = interleaved[i] < 0 ? -interleaved[i] : interleaved[i];
            if (v > p) p = v;
        }
        return p;
    }

    public static double ToDb(float linear) => linear <= 1e-7 ? -140.0 : 20.0 * Math.Log10(linear);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern bool PlaySound(string sound, IntPtr module, uint flags);

    /// <summary>用系统默认设备播放 WAV 文件（异步）。</summary>
    public static void Play(string path)
    {
        PlaySound(path, IntPtr.Zero, 0x00020000 /*SND_FILENAME*/ | 0x00000001 /*SND_ASYNC*/);
    }
}
