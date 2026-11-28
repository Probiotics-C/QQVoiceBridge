using System;
using System.Collections.Generic;

namespace QQVoiceBridge.Audio;

/// <summary>给探针 / 诊断用的设备列表封装（带打印）。</summary>
internal static class AudioProbeHelper
{
    public static List<AudioDevice> SafeList(EDataFlow flow, bool includeInactive, Action<string> log)
    {
        var result = new List<AudioDevice>();
        try
        {
            log(flow == EDataFlow.Render ? "=== 播放设备 ===" : "=== 录音设备 ===");
            foreach (var d in Devices.List(flow, includeInactive))
            {
                result.Add(d);
                log($"  [{(d.IsActive ? "活动" : d.State.ToString())}] {d.Display}");
                log($"        id={d.Id}");
            }
            log("");
        }
        catch (Exception ex)
        {
            log("枚举设备失败: " + ex.Message);
        }
        return result;
    }
}
