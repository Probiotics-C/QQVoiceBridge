using System;
using System.Runtime.InteropServices;

namespace QQVoiceBridge.Audio;

/// <summary>设备混音格式的轻量描述（从 WAVEFORMATEX / WAVEFORMATEXTENSIBLE 解析）。</summary>
internal sealed class AudioFormat
{
    public int Rate;
    public int Channels;
    public int Bits;
    public int BlockAlign;
    public bool IsFloat;

    public int BytesPerSample => Math.Max(1, Bits / 8);

    public static AudioFormat FromPointer(IntPtr p)
    {
        var wf = Marshal.PtrToStructure<WAVEFORMATEX>(p);
        var f = new AudioFormat
        {
            Rate = (int)wf.nSamplesPerSec,
            Channels = wf.nChannels,
            Bits = wf.wBitsPerSample,
            BlockAlign = wf.nBlockAlign,
            IsFloat = wf.wFormatTag == WaveFormatTag.IeeeFloat
        };
        if (f.BlockAlign == 0) f.BlockAlign = Math.Max(1, f.Channels * f.BytesPerSample);

        if (wf.wFormatTag == WaveFormatTag.Extensible && wf.cbSize >= 22)
        {
            // SubFormat GUID 位于 WAVEFORMATEX 之后（偏移 24 = 18 + 2 + 4）
            var sub = Marshal.PtrToStructure<Guid>(IntPtr.Add(p, 24));
            f.IsFloat = sub == KsSubFormat.IeeeFloat;
        }
        return f;
    }

    /// <summary>生成 48k / 立体声 / PCM16 的 WAVEFORMATEX 内存块（用于渲染请求）。</summary>
    public static IntPtr BuildPcm16Stereo(int rate)
    {
        var wf = new WAVEFORMATEX
        {
            wFormatTag = WaveFormatTag.Pcm,
            nChannels = 2,
            nSamplesPerSec = (uint)rate,
            wBitsPerSample = 16,
            nBlockAlign = 4,
            nAvgBytesPerSec = (uint)(rate * 4),
            cbSize = 0
        };
        IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf<WAVEFORMATEX>());
        Marshal.StructureToPtr(wf, p, false);
        return p;
    }

    public override string ToString() => $"{Rate}Hz {Channels}ch {(IsFloat ? "float" : "pcm")}{Bits}";
}

/// <summary>
/// 内部统一管线格式：48000Hz / 2ch / float32。
/// 负责「任意设备格式 → 管线格式」和「管线格式 → 任意设备格式」的转换（含线性重采样）。
/// </summary>
internal sealed class FormatConverter
{
    public const int PipeRate = 48000;

    private readonly AudioFormat _in;
    private readonly AudioFormat _out;
    private float[] _inBuf = Array.Empty<float>();
    private double _inPos;
    private float[] _outBuf = Array.Empty<float>();
    private double _outPos;

    public FormatConverter(AudioFormat input, AudioFormat output)
    {
        _in = input;
        _out = output;
    }

    // -----------------------------------------------------------------------
    // 设备格式 → 48000 立体声 float
    // -----------------------------------------------------------------------
    public float[] ToPipe(IntPtr data, int frames, bool silent, out int outFrames)
    {
        outFrames = 0;
        if (_in == null || frames <= 0) return Array.Empty<float>();

        int need = frames * 2;
        if (_inBuf.Length < need) _inBuf = new float[need];

        if (silent || data == IntPtr.Zero) Array.Clear(_inBuf, 0, need);
        else ReadSamples(data, frames, _inBuf);

        if (_in.Rate == PipeRate)
        {
            outFrames = frames;
            return _inBuf;
        }

        // 线性重采样（相位跨块保持，避免块边界爆音）
        int maxOut = (int)Math.Ceiling(frames * (double)PipeRate / _in.Rate) + 2;
        if (_inBuf2.Length < maxOut * 2) _inBuf2 = new float[maxOut * 2];
        float[] outArr = _inBuf2;
        int o = 0;
        double step = _in.Rate / (double)PipeRate;
        double pos = _inPos;

        while (true)
        {
            int i = (int)pos;
            if (i + 1 >= frames) break;             // 需要 i 与 i+1 两个样点
            if (o + 1 >= outArr.Length) break;
            double frac = pos - i;
            float l0 = _inBuf[i * 2], l1 = _inBuf[(i + 1) * 2];
            float r0 = _inBuf[i * 2 + 1], r1 = _inBuf[(i + 1) * 2 + 1];
            outArr[o++] = (float)(l0 + (l1 - l0) * frac);
            outArr[o++] = (float)(r0 + (r1 - r0) * frac);
            pos += step;
        }
        _inPos = pos - frames;                      // 转到下一块的坐标系

        outFrames = o / 2;
        return outArr;
    }

    private float[] _inBuf2 = Array.Empty<float>();

    private void ReadSamples(IntPtr data, int frames, float[] dst)
    {
        int ch = Math.Max(1, _in.Channels);
        int bps = _in.BytesPerSample;

        unsafe
        {
            if (_in.IsFloat && bps == 4)
            {
                float* s = (float*)data;
                for (int i = 0; i < frames; i++)
                {
                    float l = s[(long)i * ch];
                    dst[i * 2] = l;
                    dst[i * 2 + 1] = ch >= 2 ? s[(long)i * ch + 1] : l;
                }
                return;
            }

            if (!_in.IsFloat && bps == 2)
            {
                short* s = (short*)data;
                const float k = 1f / 32768f;
                for (int i = 0; i < frames; i++)
                {
                    float l = s[(long)i * ch] * k;
                    dst[i * 2] = l;
                    dst[i * 2 + 1] = ch >= 2 ? s[(long)i * ch + 1] * k : l;
                }
                return;
            }

            if (!_in.IsFloat && bps == 4)
            {
                int* s = (int*)data;
                const float k = 1f / 2147483648f;
                for (int i = 0; i < frames; i++)
                {
                    float l = (float)(s[(long)i * ch] * (double)k);
                    dst[i * 2] = l;
                    dst[i * 2 + 1] = ch >= 2 ? (float)(s[(long)i * ch + 1] * (double)k) : l;
                }
                return;
            }

            if (!_in.IsFloat && bps == 3)
            {
                byte* s = (byte*)data;
                const float k = 1f / 8388608f;
                for (int i = 0; i < frames; i++)
                {
                    long off = (long)i * ch * 3;
                    int v0 = (s[off + 2] << 16) | (s[off + 1] << 8) | s[off];
                    if ((v0 & 0x800000) != 0) v0 |= unchecked((int)0xFF000000);
                    dst[i * 2] = v0 * k;
                    if (ch >= 2)
                    {
                        int v1 = (s[off + 5] << 16) | (s[off + 4] << 8) | s[off + 3];
                        if ((v1 & 0x800000) != 0) v1 |= unchecked((int)0xFF000000);
                        dst[i * 2 + 1] = v1 * k;
                    }
                    else dst[i * 2 + 1] = v0 * k;
                }
                return;
            }
        }

        // 位深 8bit 等少见格式：简单当作无符号采样
        unsafe
        {
            if (!_in.IsFloat && bps == 1)
            {
                byte* s = (byte*)data;
                for (int i = 0; i < frames; i++)
                {
                    float l = (s[(long)i * ch] - 128) / 128f;
                    dst[i * 2] = l;
                    dst[i * 2 + 1] = ch >= 2 ? (s[(long)i * ch + 1] - 128) / 128f : l;
                }
                return;
            }
        }

        Array.Clear(dst, 0, frames * 2);
    }

    // -----------------------------------------------------------------------
    // 48000 立体声 float → 设备格式
    // -----------------------------------------------------------------------
    public int WriteDevice(float[] pipe, int pipeFrames, IntPtr dst, int dstFrames, float gain)
    {
        if (_out == null || pipeFrames <= 0 || dstFrames <= 0) return 0;

        float[] src = pipe;
        int srcFrames = pipeFrames;

        if (_out.Rate != PipeRate)
        {
            int maxOut = (int)Math.Ceiling(srcFrames * (double)_out.Rate / PipeRate) + 2;
            if (_outBuf.Length < maxOut * 2) _outBuf = new float[maxOut * 2];
            int o = 0;
            double step = PipeRate / (double)_out.Rate;
            double pos = _outPos;
            while (true)
            {
                int i = (int)pos;
                if (i + 1 >= srcFrames) break;
                if (o + 1 >= _outBuf.Length) break;
                double frac = pos - i;
                _outBuf[o++] = (float)(src[i * 2] + (src[(i + 1) * 2] - src[i * 2]) * frac);
                _outBuf[o++] = (float)(src[i * 2 + 1] + (src[(i + 1) * 2 + 1] - src[i * 2 + 1]) * frac);
                pos += step;
            }
            _outPos = pos - srcFrames;
            src = _outBuf;
            srcFrames = o / 2;
        }

        int ch = Math.Max(1, _out.Channels);
        int bps = _out.BytesPerSample;
        int n = Math.Min(srcFrames, dstFrames);
        if (n <= 0) return 0;

        unsafe
        {
            if (_out.IsFloat && bps == 4)
            {
                float* d = (float*)dst;
                for (int i = 0; i < n; i++)
                {
                    d[(long)i * ch] = src[i * 2] * gain;
                    if (ch >= 2) d[(long)i * ch + 1] = src[i * 2 + 1] * gain;
                    for (int c = 2; c < ch; c++) d[(long)i * ch + c] = 0f;
                }
                return n;
            }

            if (!_out.IsFloat && bps == 2)
            {
                short* d = (short*)dst;
                for (int i = 0; i < n; i++)
                {
                    d[(long)i * ch] = Clamp16(src[i * 2] * gain);
                    if (ch >= 2) d[(long)i * ch + 1] = Clamp16(src[i * 2 + 1] * gain);
                    for (int c = 2; c < ch; c++) d[(long)i * ch + c] = 0;
                }
                return n;
            }

            if (!_out.IsFloat && bps == 4)
            {
                int* d = (int*)dst;
                for (int i = 0; i < n; i++)
                {
                    d[(long)i * ch] = Clamp32(src[i * 2] * gain);
                    if (ch >= 2) d[(long)i * ch + 1] = Clamp32(src[i * 2 + 1] * gain);
                    for (int c = 2; c < ch; c++) d[(long)i * ch + c] = 0;
                }
                return n;
            }

            if (!_out.IsFloat && bps == 3)
            {
                byte* d = (byte*)dst;
                for (int i = 0; i < n; i++)
                {
                    Write24(d + (long)i * ch * 3, src[i * 2] * gain);
                    if (ch >= 2) Write24(d + (long)i * ch * 3 + 3, src[i * 2 + 1] * gain);
                }
                return n;
            }
        }

        return 0;
    }

    private static unsafe void Write24(byte* p, float v)
    {
        int s = Clamp32(v) >> 8;
        p[0] = (byte)(s & 0xFF);
        p[1] = (byte)((s >> 8) & 0xFF);
        p[2] = (byte)((s >> 16) & 0xFF);
    }

    private static short Clamp16(float v)
    {
        int i = (int)(v * 32767f);
        if (i > 32767) i = 32767;
        if (i < -32768) i = -32768;
        return (short)i;
    }

    private static int Clamp32(float v)
    {
        double d = (double)v * 2147483647.0;
        if (d > 2147483647.0) return int.MaxValue;
        if (d < -2147483648.0) return int.MinValue;
        return (int)d;
    }
}
