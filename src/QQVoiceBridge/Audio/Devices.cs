using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace QQVoiceBridge.Audio;

internal sealed class AudioDevice
{
    public string Id = "";
    public string Name = "";
    public string Description = "";
    public EDataFlow Flow;
    public DeviceState State;

    public bool IsActive => (State & DeviceState.Active) != 0;

    /// <summary>疑似虚拟声卡（大饼 / VB-Cable / VoiceMeeter 等）。</summary>
    public bool IsVirtual =>
        Contains(Name, "Dubbing") || Contains(Description, "Dubbing") ||
        Contains(Name, "CABLE") || Contains(Description, "CABLE") ||
        Contains(Name, "VoiceMeeter") || Contains(Name, "Virtual");

    public bool IsDubbing =>
        Contains(Name, "Dubbing") || Contains(Description, "Dubbing");

    public string Display =>
        string.IsNullOrEmpty(Description) || Description == Name ? Name : $"{Name} · {Description}";

    public override string ToString() => Display;

    internal static bool Contains(string s, string what) =>
        !string.IsNullOrEmpty(s) && s.IndexOf(what, StringComparison.OrdinalIgnoreCase) >= 0;
}

internal static class Devices
{
    private static IMMDeviceEnumerator _enum;
    private static readonly Dictionary<string, (string Name, string Desc)> _nameCache = new();

    internal static IMMDeviceEnumerator Enumerator
    {
        get
        {
            if (_enum == null)
            {
                try { _enum = (IMMDeviceEnumerator)new MMDeviceEnumerator(); }
                catch (COMException ex) { throw new InvalidOperationException("无法初始化音频设备枚举器: 0x" + ex.HResult.ToString("X8"), ex); }
            }
            return _enum;
        }
    }

    public static List<AudioDevice> List(EDataFlow flow, bool includeInactive = false)
    {
        var result = new List<AudioDevice>();
        var mask = includeInactive ? DeviceState.All : DeviceState.Active;
        int hr = Enumerator.EnumAudioEndpoints(flow, mask, out IMMDeviceCollection col);
        if (hr != 0 || col == null) return result;

        col.GetCount(out int count);
        for (int i = 0; i < count; i++)
        {
            if (col.Item(i, out IMMDevice dev) != 0 || dev == null) continue;
            if (dev.GetId(out string id) != 0) continue;
            dev.GetState(out DeviceState st);
            var (name, desc) = LookupName(id, flow);
            result.Add(new AudioDevice { Id = id, Name = name, Description = desc, Flow = flow, State = st });
            Marshal.ReleaseComObject(dev);
        }
        Marshal.ReleaseComObject(col);

        result.Sort((a, b) =>
        {
            int va = a.IsVirtual ? 1 : 0, vb = b.IsVirtual ? 1 : 0;
            if (va != vb) return va - vb;
            return string.Compare(a.Name, b.Name, StringComparison.CurrentCulture);
        });
        return result;
    }

    public static AudioDevice GetDefault(EDataFlow flow, ERole role)
    {
        int hr = Enumerator.GetDefaultAudioEndpoint(flow, role, out IMMDevice dev);
        if (hr != 0 || dev == null) return null;
        dev.GetId(out string id);
        dev.GetState(out DeviceState st);
        var (name, desc) = LookupName(id, flow);
        Marshal.ReleaseComObject(dev);
        return new AudioDevice { Id = id, Name = name, Description = desc, Flow = flow, State = st };
    }

    public static IMMDevice OpenDevice(string id)
    {
        int hr = Enumerator.GetDevice(id, out IMMDevice dev);
        if (hr != 0 || dev == null) throw new InvalidOperationException("找不到音频设备（可能已被拔出）HR=0x" + hr.ToString("X8"));
        return dev;
    }

    public static IAudioClient CreateAudioClient(IMMDevice device)
    {
        Guid iid = new("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2");
        int hr = device.Activate(ref iid, ClsCtx.All, IntPtr.Zero, out object o);
        if (hr != 0 || o == null) throw new InvalidOperationException("激活音频客户端失败 HR=0x" + hr.ToString("X8"));
        return (IAudioClient)o;
    }

    // ---- 名称查询：直接读注册表，避免 PROPVARIANT 编组 ----
    private static (string Name, string Desc) LookupName(string id, EDataFlow flow)
    {
        if (_nameCache.TryGetValue(id, out var cached)) return cached;

        string name = "", desc = "";
        try
        {
            string guid = id.Length >= 38 ? id.Substring(id.Length - 38, 38) : id;
            string path = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\{(flow == EDataFlow.Render ? "Render" : "Capture")}\{guid}\Properties";
            using RegistryKey key = Registry.LocalMachine.OpenSubKey(path);
            if (key != null)
            {
                name = key.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string ?? "";
                desc = key.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string ?? "";
            }
        }
        catch { /* 忽略 */ }

        if (string.IsNullOrWhiteSpace(name)) name = flow == EDataFlow.Render ? "播放设备" : "录音设备";
        var r = (name.Trim(), desc.Trim());
        _nameCache[id] = r;
        return r;
    }

    /// <summary>把某个端点设为系统默认设备（三个角色都设）。</summary>
    public static bool SetDefaultEndpoint(string deviceId, out string error)
    {
        return UsePolicy(pc =>
        {
            foreach (var role in new[] { ERole.Console, ERole.Multimedia, ERole.Communications })
            {
                int hr = pc.SetDefaultEndpoint(deviceId, role);
                if (hr != 0) return hr;
            }
            return 0;
        }, "SetDefaultEndpoint", out error);
    }

    /// <summary>显示/隐藏（启用/禁用）某个音频端点。</summary>
    public static bool SetEndpointVisible(string deviceId, bool visible, out string error)
    {
        return UsePolicy(pc => pc.SetEndpointVisibility(deviceId, visible), "SetEndpointVisibility", out error);
    }

    /// <summary>把某个端点设为系统默认设备（指定角色）。</summary>
    public static bool SetDefaultEndpoint(string deviceId, ERole role, out string error)
    {
        return UsePolicy(pc => pc.SetDefaultEndpoint(deviceId, role), "SetDefaultEndpoint", out error);
    }

    private static bool UsePolicy(Func<IPolicyConfig, int> action, string what, out string error)
    {
        error = null;
        object cfg = null;
        try
        {
            try { cfg = new CPolicyConfigClient(); }
            catch { cfg = new CPolicyConfigVistaClient(); }
            var pc = (IPolicyConfig)cfg;
            int hr = action(pc);
            if (hr != 0)
            {
                error = what + " 失败 HR=0x" + hr.ToString("X8");
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            if (cfg != null && Marshal.IsComObject(cfg)) Marshal.ReleaseComObject(cfg);
        }
    }
}
