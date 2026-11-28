using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using QQVoiceBridge.Audio;

namespace QQVoiceBridge;

/// <summary>命令行诊断子命令（用于开发期验证系统接口是否可用）。</summary>
internal static class Diag
{
    public static int Run(string[] args)
    {
        ConsoleHelper.Attach();
        string cmd = args.Length > 0 ? args[0] : "";
        var log = new StringBuilder();
        string logPath = Path.Combine(Path.GetTempPath(), "qvb_diag.txt");
        try { File.WriteAllText(logPath, ""); } catch { }
        void W(string s = "")
        {
            log.AppendLine(s);
            try { Console.WriteLine(s); } catch { }
            try { File.AppendAllText(logPath, s + Environment.NewLine, new UTF8Encoding(true)); } catch { }
        }

        try
        {
            switch (cmd)
            {
                case "--policy-test": PolicyTest(W); break;
                case "--enable-mix": EnableStereoMix(W); break;
                case "--stats": Stats(W); break;
                case "--bridgetest": BridgeTest(W); break;
                case "--recordtest": RecordTest(W); break;
                case "--tone": ToneTest(W); break;
                case "--disable-mix": EnableStereoMix(W, false); break;
                case "--set-mic": SetMic(W, args.Length > 1 ? args[1] : "Dubbing"); break;
                default:
                    W("未知命令: " + cmd);
                    break;
            }
        }
        catch (Exception ex)
        {
            W("异常: " + ex);
        }

        try
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "qvb_diag.txt"), log.ToString(), new UTF8Encoding(true));
        }
        catch { }
        return 0;
    }

    private static void Stats(Action<string> W)
    {
        foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
        {
            var r = Devices.GetDefault(EDataFlow.Render, role);
            var c = Devices.GetDefault(EDataFlow.Capture, role);
            W($"{role,-15} 播放={r?.Display}   录音={c?.Display}");
        }
    }

    private static void PolicyTest(Action<string> W)
    {
        W("---- 默认设备切换测试 ----");
        var roles = new[] { ERole.Console, ERole.Multimedia, ERole.Communications };
        var beforeCapture = new Dictionary<ERole, AudioDevice>();
        var beforeRender = new Dictionary<ERole, AudioDevice>();

        foreach (var role in roles)
        {
            beforeCapture[role] = Devices.GetDefault(EDataFlow.Capture, role);
            beforeRender[role] = Devices.GetDefault(EDataFlow.Render, role);
            W($"[前] {role,-15} 录音={beforeCapture[role]?.Display}");
        }

        var mic = Devices.List(EDataFlow.Capture, true).Find(d => d.IsDubbing);
        if (mic == null) { W("找不到 Dubbing Microphone"); return; }

        bool ok = Devices.SetDefaultEndpoint(mic.Id, out string err);
        W($"SetDefaultEndpoint(Dubbing Microphone) => {ok} {err}");
        Thread.Sleep(400);

        foreach (var role in roles)
        {
            var now = Devices.GetDefault(EDataFlow.Capture, role);
            W($"[后] {role,-15} 录音={now?.Display}  {(now?.Id == mic.Id ? "✔ 已切换" : "✘ 未切换")}");
        }

        // 还原
        foreach (var role in roles)
            if (beforeCapture[role] != null) Devices.SetDefaultEndpoint(beforeCapture[role].Id, role, out _);
        Thread.Sleep(300);
        foreach (var role in roles)
        {
            var now = Devices.GetDefault(EDataFlow.Capture, role);
            W($"[还原] {role,-15} 录音={now?.Display}");
        }
    }

    private static void EnableStereoMix(Action<string> W) => EnableStereoMix(W, true);

    private static void EnableStereoMix(Action<string> W, bool enable)
    {
        W("---- " + (enable ? "启用" : "禁用") + "立体声混音 ----");
        var mix = Devices.List(EDataFlow.Capture, true).Find(d =>
            d.Name.Contains("立体声混音") || d.Name.Contains("Stereo Mix", StringComparison.OrdinalIgnoreCase));
        if (mix == null) { W("系统里没有立体声混音设备"); return; }

        W($"目标: {mix.Display}  当前状态={mix.State}");
        bool ok = Devices.SetEndpointVisible(mix.Id, enable, out string err);
        W($"SetEndpointVisibility({enable}) => {ok} {err}");
        Thread.Sleep(600);
        var after = Devices.List(EDataFlow.Capture, true).Find(d => d.Id == mix.Id);
        W($"之后状态: {after?.State}");
    }

    /// <summary>把三个角色的默认麦克风都设成指定名称的设备。</summary>
    private static void SetMic(Action<string> W, string match)
    {
        var dev = Devices.List(EDataFlow.Capture, true).Find(d =>
            d.Name.Contains(match, StringComparison.OrdinalIgnoreCase) ||
            d.Description.Contains(match, StringComparison.OrdinalIgnoreCase));
        if (dev == null) { W("找不到包含「" + match + "」的录音设备"); return; }

        W("设为默认麦克风: " + dev.Display);
        foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
        {
            bool ok = Devices.SetDefaultEndpoint(dev.Id, role, out string err);
            W($"  {role,-15} => {ok} {err}");
        }
    }

    /// <summary>往大饼虚拟输出播一段测试音（便于人工验证电平）。</summary>
    private static void ToneTest(Action<string> W)
    {
        var renders = Devices.List(EDataFlow.Render, true);
        var dubbingSpeaker = renders.Find(d => d.IsDubbing) ?? renders.Find(d => d.IsActive);
        if (dubbingSpeaker == null) { W("没有可用播放设备"); return; }
        W("播放 4 秒测试音 → " + dubbingSpeaker.Display);
        Probe.PlayBlocking(dubbingSpeaker.Id, Tone.Generate(4.0, 0.25f));
        W("完成");
    }

    /// <summary>验证自检录音：录 3 秒并写 WAV。</summary>
    private static void RecordTest(Action<string> W)
    {
        var renders = Devices.List(EDataFlow.Render, true);
        var captures = Devices.List(EDataFlow.Capture, true);
        var dubbingSpeaker = renders.Find(d => d.IsDubbing);
        var dubbingMic = captures.Find(d => d.IsDubbing);
        if (dubbingSpeaker == null || dubbingMic == null) { W("缺少大饼虚拟设备"); return; }

        using var bridge = new Bridge();
        bridge.Start(new BridgeOptions { SourceId = dubbingMic.Id, SourceIsLoopback = false });
        bridge.StartRecording(10);
        W("开始录音 3 秒…");

        var tone = Tone.Generate(2.0, 0.25f);
        var th = new Thread(() => { try { Probe.PlayBlocking(dubbingSpeaker.Id, tone); } catch { } }) { IsBackground = true };
        th.Start();

        float maxPeak = 0;
        for (int i = 0; i < 30; i++)
        {
            if (bridge.SourcePeak > maxPeak) maxPeak = bridge.SourcePeak;
            Thread.Sleep(100);
        }

        byte[] wav = bridge.StopRecording();
        string path = Path.Combine(Path.GetTempPath(), "qvb_recordtest.wav");
        File.WriteAllBytes(path, wav);
        W($"峰值 {WavFile.ToDb(maxPeak):0.0} dBFS · WAV {wav.Length} 字节 · {path}");
        W(wav.Length > 100000 ? "结论: 录音链路 OK" : "结论: 录音数据太少 ✘");
        bridge.Stop();
    }

    /// <summary>端到端测试：Dubbing Microphone → 扬声器，同时往 Dubbing Speaker 放测试音。</summary>
    private static void BridgeTest(Action<string> W)
    {
        var renders = Devices.List(EDataFlow.Render, true);
        var captures = Devices.List(EDataFlow.Capture, true);

        var dubbingSpeaker = renders.Find(d => d.IsDubbing);
        var dubbingMic = captures.Find(d => d.IsDubbing);
        var speaker = renders.Find(d =>(!d.IsVirtual) && (d.Name.Contains("扬声器") || d.Name.Contains("Speakers", StringComparison.OrdinalIgnoreCase)));

        if (dubbingSpeaker == null || dubbingMic == null)
        {
            W("缺少大饼虚拟设备，跳过");
            return;
        }

        W("---- 桥接端到端测试 ----");
        W($"源  : {dubbingMic.Display}");
        W($"目标: {speaker?.Display ?? "（不转接）"}");

        using var bridge = new Bridge();
        bridge.Log += s => W("[bridge] " + s);
        bridge.Start(new BridgeOptions
        {
            SourceId = dubbingMic.Id,
            SourceIsLoopback = false,
            TargetId = speaker?.Id,
            Gain = 1f
        });

        var tone = Tone.Generate(2.0, 0.25f);
        var th = new Thread(() =>
        {
            try { Probe.PlayBlocking(dubbingSpeaker.Id, tone); }
            catch (Exception ex) { W("播放测试音失败: " + ex.Message); }
        }) { IsBackground = true };
        th.Start();

        float maxSrc = 0, maxDst = 0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < 2600)
        {
            if (bridge.SourcePeak > maxSrc) maxSrc = bridge.SourcePeak;
            if (bridge.TargetPeak > maxDst) maxDst = bridge.TargetPeak;
            Thread.Sleep(40);
        }

        W($"来源峰值 {WavFile.ToDb(maxSrc):0.0} dBFS   目标峰值 {WavFile.ToDb(maxDst):0.0} dBFS   欠载次数 {bridge.Underruns}");
        W(maxSrc > 0.01f ? "结论: 采集链路 OK" : "结论: 采集无信号 ✘");
        bridge.Stop();
    }
}

internal static class ConsoleHelper
{
    public static void Attach()
    {
        try
        {
            if (!NativeMethods.AttachConsole(-1)) return;
            var stdout = Console.OpenStandardOutput();
            var w = new StreamWriter(stdout, new UTF8Encoding(false)) { AutoFlush = true };
            Console.SetOut(w);
        }
        catch { }
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool AttachConsole(int processId);
    }
}
