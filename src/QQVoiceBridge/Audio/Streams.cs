using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace QQVoiceBridge.Audio;

internal static class Pcm
{
    public const int Rate = 48000;
    public const int Channels = 2;
}

/// <summary>采集流：录音设备采集，或播放设备的环回（loopback）采集。</summary>
internal sealed class CaptureStream : IDisposable
{
    private const int BufferMs = 300;

    private readonly IMMDevice _device;
    private readonly IAudioClient _client;
    private readonly IAudioCaptureClient _capture;
    private readonly FormatConverter _conv;
    private IntPtr _mixFormatPtr;
    private Thread _thread;
    private volatile bool _running;
    private float _peak;

    public AudioFormat Format { get; }
    public bool IsLoopback { get; }
    public uint BufferFrames { get; private set; }
    public long TotalFrames { get; private set; }

    /// <summary>48000Hz 立体声 float 数据回调（数组会被复用，不要保存引用）。</summary>
    public Action<float[], int> OnSamples { get; set; }

    public float Peak => Volatile.Read(ref _peak);

    public CaptureStream(string deviceId, bool loopback)
    {
        IsLoopback = loopback;
        _device = Devices.OpenDevice(deviceId);
        _client = Devices.CreateAudioClient(_device);

        int hr = _client.GetMixFormat(out _mixFormatPtr);
        if (hr != 0 || _mixFormatPtr == IntPtr.Zero)
            throw new InvalidOperationException("读取设备格式失败 HR=0x" + hr.ToString("X8"));
        Format = AudioFormat.FromPointer(_mixFormatPtr);

        // 采集采用轮询读取，不需要事件回调（兼容性最好，尤其是环回）
        var flags = AudioClientStreamFlags.NoPersist;
        if (loopback) flags |= AudioClientStreamFlags.Loopback;

        hr = _client.Initialize(AudioClientShareMode.Shared, flags, BufferMs * 10000L, 0, _mixFormatPtr, IntPtr.Zero);
        if (hr != 0 && loopback)
        {
            // 退一步：不带 NoPersist 再试一次
            hr = _client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback,
                BufferMs * 10000L, 0, _mixFormatPtr, IntPtr.Zero);
        }
        if (hr != 0)
        {
            string hint = hr == unchecked((int)0x88890008) ? "（设备不支持环回采集）" : "";
            throw new InvalidOperationException($"初始化采集失败 HR=0x{hr:X8}{hint} / {Format}");
        }

        _client.GetBufferSize(out uint bf);
        BufferFrames = bf;

        Guid iid = new("C8ADBD64-E71E-48a0-A4DE-185C395CD317");
        hr = _client.GetService(ref iid, out object svc);
        if (hr != 0 || svc == null) throw new InvalidOperationException("获取采集接口失败 HR=0x" + hr.ToString("X8"));
        _capture = (IAudioCaptureClient)svc;

        _conv = new FormatConverter(Format, null);
    }

    public void Start()
    {
        if (_running) return;
        int hr = _client.Start();
        if (hr != 0) throw new InvalidOperationException("启动采集失败 HR=0x" + hr.ToString("X8"));
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "qvb-capture" };
        _thread.Start();
    }

    private void Loop()
    {
        while (_running)
        {
            try
            {
                if (_capture.GetNextPacketSize(out uint packet) != 0 || packet == 0)
                {
                    Thread.Sleep(3);
                    continue;
                }

                while (packet > 0 && _running)
                {
                    int hr = _capture.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _);
                    if (hr != 0 || frames == 0) break;

                    bool silent = (flags & AudioClientBufferFlags.Silent) != 0;
                    float[] pipe = _conv.ToPipe(data, (int)frames, silent, out int outFrames);
                    if (outFrames > 0)
                    {
                        TotalFrames += outFrames;
                        UpdatePeak(pipe, outFrames);
                        OnSamples?.Invoke(pipe, outFrames);
                    }
                    _capture.ReleaseBuffer(frames);
                    _capture.GetNextPacketSize(out packet);
                }
            }
            catch
            {
                Thread.Sleep(10);
            }
            Thread.Sleep(2);
        }
    }

    private void UpdatePeak(float[] buf, int frames)
    {
        float p = 0;
        int n = frames * 2;
        for (int i = 0; i < n; i++)
        {
            float v = buf[i] < 0 ? -buf[i] : buf[i];
            if (v > p) p = v;
        }
        float old = _peak;
        Volatile.Write(ref _peak, p > old ? p : old * 0.6f);
    }

    public void Dispose()
    {
        _running = false;
        try { _client.Stop(); } catch { }
        try { _thread?.Join(400); } catch { }
        try { if (_capture != null && Marshal.IsComObject(_capture)) Marshal.ReleaseComObject(_capture); } catch { }
        try { if (_client != null && Marshal.IsComObject(_client)) Marshal.ReleaseComObject(_client); } catch { }
        try { if (_device != null && Marshal.IsComObject(_device)) Marshal.ReleaseComObject(_device); } catch { }
        if (_mixFormatPtr != IntPtr.Zero)
        {
            try { Marshal.FreeCoTaskMem(_mixFormatPtr); } catch { }
            _mixFormatPtr = IntPtr.Zero;
        }
    }
}

/// <summary>渲染流：把 48000Hz 立体声 float 写入某个播放设备。</summary>
internal sealed class RenderStream : IDisposable
{
    private const int BufferMs = 120;

    private readonly IMMDevice _device;
    private readonly IAudioClient _client;
    private readonly IAudioRenderClient _render;
    private readonly FormatConverter _conv;
    private IntPtr _event;
    private IntPtr _mixFormatPtr;
    private Thread _thread;
    private volatile bool _running;
    private float[] _pipeBuf = Array.Empty<float>();

    public AudioFormat Format { get; }
    public uint BufferFrames { get; private set; }
    public int Underruns { get; private set; }
    public float Peak { get; private set; }

    /// <summary>拉取回调：把最多 maxFrames 帧 48k 立体声写进 buffer，返回实际帧数。</summary>
    public Func<float[], int, int> Pull { get; set; }

    public RenderStream(string deviceId)
    {
        _device = Devices.OpenDevice(deviceId);
        _client = Devices.CreateAudioClient(_device);

        int hr;
        IntPtr req = AudioFormat.BuildPcm16Stereo(Pcm.Rate);
        try
        {
            hr = _client.Initialize(AudioClientShareMode.Shared,
                AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.NoPersist |
                AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
                BufferMs * 10000L, 0, req, IntPtr.Zero);
        }
        finally { Marshal.FreeHGlobal(req); }

        if (hr == 0)
        {
            Format = new AudioFormat { Rate = Pcm.Rate, Channels = 2, Bits = 16, BlockAlign = 4, IsFloat = false };
        }
        else
        {
            hr = _client.GetMixFormat(out _mixFormatPtr);
            if (hr != 0) throw new InvalidOperationException("读取设备格式失败 HR=0x" + hr.ToString("X8"));
            Format = AudioFormat.FromPointer(_mixFormatPtr);
            hr = _client.Initialize(AudioClientShareMode.Shared,
                AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.NoPersist,
                BufferMs * 10000L, 0, _mixFormatPtr, IntPtr.Zero);
            if (hr != 0) throw new InvalidOperationException($"初始化播放失败 HR=0x{hr:X8} / {Format}");
        }

        _client.GetBufferSize(out uint bf);
        BufferFrames = bf;

        Guid iid = new("F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
        hr = _client.GetService(ref iid, out object svc);
        if (hr != 0 || svc == null) throw new InvalidOperationException("获取渲染接口失败 HR=0x" + hr.ToString("X8"));
        _render = (IAudioRenderClient)svc;

        _conv = new FormatConverter(null, Format);
    }

    public void Start()
    {
        if (_running) return;
        _event = CreateEventW(IntPtr.Zero, false, false, null);
        _client.SetEventHandle(_event);
        int hr = _client.Start();
        if (hr != 0) throw new InvalidOperationException("启动播放失败 HR=0x" + hr.ToString("X8"));
        _running = true;
        _thread = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.Highest, Name = "qvb-render" };
        _thread.Start();
    }

    private void Loop()
    {
        while (_running)
        {
            try
            {
                if (_client.GetCurrentPadding(out uint pad) != 0) { Thread.Sleep(5); continue; }
                uint avail = BufferFrames > pad ? BufferFrames - pad : 0;
                if (avail == 0) { WaitForSingleObject(_event, 8); continue; }

                int needPipe = (int)((long)avail * Pcm.Rate / Math.Max(1, Format.Rate)) + 2;
                if (_pipeBuf.Length < needPipe * 2) _pipeBuf = new float[needPipe * 2];

                int got = Pull?.Invoke(_pipeBuf, needPipe) ?? 0;
                if (got > needPipe) got = needPipe;

                if (_render.GetBuffer(avail, out IntPtr p) != 0) { Thread.Sleep(3); continue; }
                int written = _conv.WriteDevice(_pipeBuf, got, p, (int)avail, 1f);
                if (written < 0) written = 0;
                if (written < avail)
                {
                    ZeroFrom(p, written, (int)avail);
                    Underruns++;
                }
                _render.ReleaseBuffer(avail, 0);
            }
            catch
            {
                Thread.Sleep(10);
            }
        }
    }

    private unsafe void ZeroFrom(IntPtr p, int fromFrame, int totalFrames)
    {
        int b = Format.BlockAlign;
        if (fromFrame >= totalFrames) return;
        byte* basePtr = (byte*)p + (long)fromFrame * b;
        long bytes = (long)(totalFrames - fromFrame) * b;
        for (long i = 0; i < bytes; i++) basePtr[i] = 0;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateEventW(IntPtr attr, bool manual, bool initial, string name);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint ms);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    public void Dispose()
    {
        _running = false;
        try { _client.Stop(); } catch { }
        try { _thread?.Join(400); } catch { }
        if (_event != IntPtr.Zero) { try { CloseHandle(_event); } catch { } _event = IntPtr.Zero; }
        try { if (_render != null && Marshal.IsComObject(_render)) Marshal.ReleaseComObject(_render); } catch { }
        try { if (_client != null && Marshal.IsComObject(_client)) Marshal.ReleaseComObject(_client); } catch { }
        try { if (_device != null && Marshal.IsComObject(_device)) Marshal.ReleaseComObject(_device); } catch { }
        if (_mixFormatPtr != IntPtr.Zero)
        {
            try { Marshal.FreeCoTaskMem(_mixFormatPtr); } catch { }
            _mixFormatPtr = IntPtr.Zero;
        }
    }
}
