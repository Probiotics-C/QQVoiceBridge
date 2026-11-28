using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace QQVoiceBridge;

/// <summary>命令行探针：实测音频链路是否连通（不依赖界面）。</summary>
internal static class Probe
{
    private static readonly StringBuilder Out = new();

    private static void W(string line = "")
    {
        Out.AppendLine(line);
        try { Console.WriteLine(line); } catch { }
    }

    public static int Run()
    {
        AttachConsole();
        W("==================== QQVoiceBridge 音频链路探针 ====================");
        W("时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        W();

        var renders = Audio.AudioProbeHelper.SafeList(Audio.EDataFlow.Render, true, W);
        var captures = Audio.AudioProbeHelper.SafeList(Audio.EDataFlow.Capture, true, W);

        var dubbingSpeaker = renders.Find(d => d.IsDubbing && d.Name.Contains("Speaker", StringComparison.OrdinalIgnoreCase))
                             ?? renders.Find(d => d.IsDubbing);
        var dubbingMic = captures.Find(d => d.IsDubbing);
        var stereoMix = captures.Find(d => d.Name.Contains("立体声混音") || d.Name.Contains("Stereo Mix", StringComparison.OrdinalIgnoreCase));
        var realtekSpeaker = renders.Find(d => d.Name.Contains("扬声器") || d.Name.Contains("Speakers", StringComparison.OrdinalIgnoreCase));

        W($"大饼变声器输出设备 : {(dubbingSpeaker == null ? "未找到" : dubbingSpeaker.Display)}");
        W($"大饼变声器麦克风   : {(dubbingMic == null ? "未找到" : dubbingMic.Display)}");
        W($"立体声混音         : {(stereoMix == null ? "未找到" : stereoMix.Display + (stereoMix.IsActive ? " (活动)" : " (非活动)"))}");
        W($"默认扬声器         : {(realtekSpeaker == null ? "未找到" : realtekSpeaker.Display)}");
        W();

        if (dubbingSpeaker == null)
        {
            W("找不到大饼虚拟输出设备，跳过链路测试。请先启动一次大饼变声器。");
            Save();
            return 1;
        }

        // ---- 测试 1：往大饼虚拟输出播放测试音，看 Dubbing Microphone 是否收到 ----
        W("---- 测试 1：播放测试音 → 大饼输出，检查 Dubbing 虚拟麦克风是否收到 ----");
        var targets = new List<(string Title, string Id, bool Loop)>
        {
            ("大饼输出环回(loopback)", dubbingSpeaker.Id, true)
        };
        if (dubbingMic != null) targets.Add(("Dubbing Microphone(录音)", dubbingMic.Id, false));

        RunChain("测试1", dubbingSpeaker.Id, targets, 2000);

        // ---- 测试 2：往默认扬声器播放，检查立体声混音能否收到（方案B） ----
        if (realtekSpeaker != null && stereoMix != null)
        {
            W();
            W("---- 测试 2：播放测试音 → 物理扬声器，检查立体声混音/环回是否收到 ----");
            var t2 = new List<(string, string, bool)>
            {
                ("扬声器环回(loopback)", realtekSpeaker.Id, true),
                ("立体声混音(录音)", stereoMix.Id, false)
            };
            RunChain("测试2", realtekSpeaker.Id, t2, 2000);
        }

        W();
        W("探针结束。结果已保存到 %TEMP%\\qvb_probe.txt");
        Save();
        return 0;
    }

    private static void RunChain(string tag, string playDevice, List<(string Title, string Id, bool Loop)> captures, int ms)
    {
        var streams = new List<Audio.CaptureStream>();
        var peaks = new float[captures.Count];

        try
        {
            for (int i = 0; i < captures.Count; i++)
            {
                try
                {
                    var s = new Audio.CaptureStream(captures[i].Id, captures[i].Loop);
                    int idx = i;
                    s.OnSamples = (buf, frames) =>
                    {
                        float p = 0;
                        for (int k = 0; k < frames * 2; k++)
                        {
                            float v = buf[k] < 0 ? -buf[k] : buf[k];
                            if (v > p) p = v;
                        }
                        if (p > peaks[idx]) peaks[idx] = p;
                    };
                    s.Start();
                    streams.Add(s);
                    W($"  + 打开采集：{captures[i].Title} [{s.Format}]");
                }
                catch (Exception ex)
                {
                    W($"  ! 打开采集失败：{captures[i].Title} → {ex.Message}");
                    streams.Add(null);
                }
            }

            Thread.Sleep(300);

            try
            {
                double playSec = ms / 1000.0;
                float[] tone = Tone.Generate(playSec, 0.25f);
                PlayBlocking(playDevice, tone);
            }
            catch (Exception ex)
            {
                W($"  ! 播放测试音失败：{ex.Message}");
            }

            Thread.Sleep(150);
        }
        finally
        {
            foreach (var s in streams) s?.Dispose();
        }

        for (int i = 0; i < captures.Count; i++)
        {
            double db = Audio.WavFile.ToDb(peaks[i]);
            string verdict = db > -45 ? "有信号 ✔" : "静音 ✘";
            W($"    {captures[i].Title,-26} 峰值 {db,7:F1} dBFS  {verdict}");
        }
    }

    internal static void PlayBlocking(string deviceId, float[] samples)
    {
        using var rs = new Audio.RenderStream(deviceId);
        int pos = 0;
        int total = samples.Length / 2;
        rs.Pull = (dst, max) =>
        {
            int n = Math.Min(max, total - pos);
            if (n <= 0) return 0;
            Array.Copy(samples, pos * 2, dst, 0, n * 2);
            pos += n;
            return n;
        };
        rs.Start();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (pos < total && sw.ElapsedMilliseconds < 15000) Thread.Sleep(10);
        Thread.Sleep(250);
    }

    private static void Save()
    {
        try
        {
            string path = Path.Combine(Path.GetTempPath(), "qvb_probe.txt");
            File.WriteAllText(path, Out.ToString(), new UTF8Encoding(true));
        }
        catch { }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetStdHandle(int nStdHandle);

    private static void AttachConsole()
    {
        try
        {
            if (!AttachConsole(-1)) return;
            var stdout = Console.OpenStandardOutput();
            var w = new StreamWriter(stdout, new UTF8Encoding(false)) { AutoFlush = true };
            Console.SetOut(w);
        }
        catch { }
    }
}

internal static class Tone
{
    /// <summary>生成 48k 立体声测试音（440Hz + 880Hz，带淡入淡出）。</summary>
    public static float[] Generate(double seconds, float amplitude)
    {
        int frames = (int)(Audio.Pcm.Rate * seconds);
        var buf = new float[frames * 2];
        double fade = 0.02;
        for (int i = 0; i < frames; i++)
        {
            double t = i / (double)Audio.Pcm.Rate;
            double env = 1.0;
            if (t < fade) env = t / fade;
            else if (t > seconds - fade) env = Math.Max(0, (seconds - t) / fade);
            double v = (Math.Sin(2 * Math.PI * 440 * t) * 0.7 + Math.Sin(2 * Math.PI * 880 * t) * 0.3) * amplitude * env;
            buf[i * 2] = (float)v;
            buf[i * 2 + 1] = (float)v;
        }
        return buf;
    }
}
