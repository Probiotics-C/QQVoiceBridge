# QQVoiceBridge · 变声 → QQ 语音消息桥接器

> Route the output of a Chinese real‑time voice changer (大饼变声器 / *Dubbing*) into **QQ voice messages**, using WASAPI loopback capture, virtual audio device routing and one‑click default‑microphone switching. Windows only, .NET 9, no third‑party dependencies.

把**大饼变声器**变声后的声音送进 **QQ 语音消息**。

程序只做系统级音频路由：**不修改 QQ、不注入任何进程、不联网、退出后不留后台服务**。

---

## 为什么需要它

QQ 语音消息录制的是「系统默认麦克风」。变声器输出的声音要么在它自带的虚拟声卡里、要么在物理扬声器里，
两条路默认都到不了 QQ。本项目把这段音频接管过来，并把 QQ 该用哪个麦克风一键设好。

```
方案 A（推荐，零转接）
  麦克风 ─► 大饼变声器 ─► [Dubbing Speaker] ═虚拟声卡═► [Dubbing Microphone] ─► QQ 语音消息

方案 B（备用，需要"立体声混音"）
  大饼变声器 ─► [Dubbing Speaker] ─► 本程序(环回采集) ─► 物理扬声器 ─► 立体声混音 ─► QQ 语音消息
                                                 或 ─► 其它虚拟声卡(CABLE Input)
```

---

## 功能

- **两种声音来源**：变声麦克风（大饼虚拟声卡，延迟最低）/ 任意播放设备的环回采集
- **可选转接**：把采集到的声音再灌进指定播放设备（虚拟声卡或物理输出）
- **一键改 QQ 麦克风**：调用 `IPolicyConfig::SetDefaultEndpoint`，同时设置 默认 / 通信 / 多媒体 三个角色
- **一键启用"立体声混音"**：多数声卡默认禁用该端点，程序通过 `IPolicyConfig::SetEndpointVisibility` 直接启用
- **实时电平与峰值**：来源 / 输出两条 dBFS 电平条，一眼看出变声是否真的在走
- **自检**：录 5 秒存成桌面 WAV 并回放，低于 −45 dBFS 会提示"没声音"
- **增益**：−12 ~ +24 dB；**耳机监听**：把桥接结果同时播一份到耳机
- 深色界面，适配 125% / 150% 缩放；快捷键 **F5** 开始/停止、**F6** 设 QQ 麦克风、**F7** 自检

技术要点：`WASAPI` 环回采集（`AUDCLNT_STREAMFLAGS_LOOPBACK`）+ `AUTOCONVERTPCM` 渲染、
环形缓冲 + 线性重采样、`WAVEFORMATEXTENSIBLE` 解析，全部手写 COM 互操作，**不依赖 NAudio**。

---

## 快速开始

### 1) 下载成品

到 [Releases](../../releases) 下载 `QQVoiceBridge-v1.0.0-win-x64.zip`，解压后双击 `QQVoiceBridge.exe`。

需要 **.NET 9 Desktop Runtime**（x64）：

```
winget install Microsoft.DotNet.DesktopRuntime.9
```

### 2) 从源码构建

```powershell
git clone https://github.com/Probiotics-C/QQVoiceBridge.git
cd QQVoiceBridge
powershell -ExecutionPolicy Bypass -File build.ps1     # 产物在 发布\
```

需要 .NET 9 SDK。仓库根目录还有 `运行.bat` / `诊断链路.bat` 两个便捷脚本。

---

## 用法

### 方案 A · 大饼虚拟声卡直连（推荐）

大饼变声器自带的虚拟声卡本身就是一个"虚拟麦克风"：往 `Dubbing Speaker` 播放的声音会原样出现在录音设备
`Dubbing Microphone` 里（本机实测两侧电平完全一致）。所以让 QQ 用这个麦克风就够了：

1. 打开大饼变声器，把它自己的「输出设备 / 扬声器」选成 **Dubbing Speaker (Dubbing Virtual Device)**
2. 本程序「① 声音来源」保持 **变声麦克风**，下拉选 **Dubbing Microphone**
3. 点 **▶ 开始**，对着麦克风说话 —— 「来源电平」条应跟着跳动
4. 点「④ **设为来源设备**」，把系统默认麦克风切成 `Dubbing Microphone`
5. 在 QQ 聊天窗口按住语音按钮说话，松手发送

> QQ 语音消息用的是「通信」角色的默认设备 —— 很多机器上它仍然是物理麦克风，这就是"变声进不去 QQ"的根因。
> 切换默认设备后要**退出 QQ 语音界面再重进**（或重启 QQ）才生效。

### 方案 B · 大饼只往物理扬声器输出

1. 「① 声音来源」选 **播放设备回环** → 选中大饼实际输出的设备
2. 点「④ **启用立体声混音**」（只需一次）
3. 点「④ **设为立体声混音**」，让 QQ 用立体声混音当麦克风
4. 注意：立体声混音会把系统**所有**正在播放的声音一起录进去；扬声器不要静音

如果希望声音重新进入大饼虚拟麦克风：勾选「② **转接到播放设备**」→ 目标选 `Dubbing Speaker`，
麦克风仍设为 `Dubbing Microphone`。

### 界面

| 区域 | 内容 |
| --- | --- |
| 顶部状态灯 | 大饼虚拟声卡 / 立体声混音 / QQ 进程 三项检测，红色表示"未找到" |
| ① 声音来源 | 变声麦克风 或 播放设备回环 + 设备下拉 + 刷新 |
| ② 目标与监听 | 不转接 / 转接到播放设备；耳机监听开关 |
| ③ 运行 | 开始、停止、增益、来源与输出电平、状态文字 |
| ④ QQ 麦克风 | 当前默认麦克风、设为来源设备、设为立体声混音、启用立体声混音、打开声音设置 |
| ⑤ 自检 | 录制 5 秒 → 存桌面 `变声自检_*.wav` + 播放回听 |
| 右侧 | 分步使用说明（方案 A / B）与注意事项 |
| 底部 | 运行日志 |

---

## 命令行诊断

```
QQVoiceBridge.exe --probe        # 全量扫描设备 + 播测试音验证链路（日志 %TEMP%\qvb_probe.txt）
QQVoiceBridge.exe --stats        # 打印三个角色的默认播放/录音设备
QQVoiceBridge.exe --set-mic Dubbing   # 把默认麦克风设成名称匹配的设备
QQVoiceBridge.exe --enable-mix   # 启用 / --disable-mix 禁用 立体声混音
QQVoiceBridge.exe --bridgetest   # 端到端：Dubbing Microphone → 扬声器
QQVoiceBridge.exe --recordtest   # 录音 3 秒，输出 %TEMP%\qvb_recordtest.wav
QQVoiceBridge.exe --tone         # 往大饼虚拟输出播 4 秒测试音
```

### 本机实测（Windows 11 / Realtek / RTX 2060 机器）

```
播放测试音 → Dubbing Speaker：
  大饼输出环回          峰值 -13.3 dBFS  ✔
  Dubbing Microphone    峰值 -13.3 dBFS  ✔   ← 虚拟声卡直连可用
桥接 Dubbing Microphone → 扬声器：来源 -13.3 / 目标 -13.3 dBFS ✔
录制 3 秒：620,204 字节 WAV ✔
默认设备切换（Console / Multimedia / Communications）✔
立体声混音（默认 Disabled）启用 / 禁用 ✔
```

---

## 常见问题

**Q：顶部「大饼虚拟声卡」是红色"未找到"？**
说明驱动没加载。启动一次大饼变声器，或重装它的虚拟声卡驱动；设备管理器里应能看到
`Dubbing Virtual Device`（`ROOT\MEDIA\0000`，服务 `DubbingAudio`）。

**Q：QQ 里说话还是原声？**
点「设为来源设备」后，退出 QQ 语音界面重进；仍不行就在 QQ 设置里手动指定麦克风。

**Q：电平条不动？**
大饼没输出（第 1 步设备选错）、没在说话，或它的"监听/试听"关闭导致不往虚拟声卡推流。

**Q：有杂音 / 断续？**
把增益调回 0 dB；确认没有两个程序同时占用同一个虚拟设备；建议 48 kHz。

**Q：安全吗？**
只调用 Windows 官方音频接口（WASAPI）与常用的 `IPolicyConfig`，等同于你在系统设置里手动点几下，
不碰 QQ 进程、不联网、不写注册表启动项。

---

## 目录结构

```
QQvoicechange(daming)\
├─ 运行.bat / 诊断链路.bat      便捷脚本
├─ build.ps1                    编译并刷新 发布\
├─ 使用说明.md                   详细中文文档
├─ src\QQVoiceBridge\
│  ├─ Audio\Interop.cs          WASAPI / COM 接口定义
│  ├─ Audio\Devices.cs          设备枚举、注册表友好名、默认设备/端点可见性
│  ├─ Audio\Formats.cs          格式解析 + 位深/声道/采样率转换（统一 48k·2ch·float）
│  ├─ Audio\Streams.cs          采集流（含环回）与渲染流
│  ├─ Audio\Bridge.cs           环形缓冲桥接引擎 + WAV 写入
│  ├─ MainForm.cs               主界面
│  ├─ Ui.cs                     深色主题控件（卡片/电平条/单选/状态灯）
│  ├─ Probe.cs / Diag.cs        链路探针与命令行诊断
│  └─ Program.cs
└─ .github\workflows\build.yml  Windows CI 构建模板
```

---

## 持续集成

仓库根目录的 `ci-build.yml.template` 是 Windows 构建工作流。想启用 CI：把它复制为
`.github/workflows/build.yml` 再提交即可（通过网页上传或使用带 `workflow` scope 的令牌，
普通 `repo` 令牌无法通过 API 创建 workflows 文件）。

---

## 免责声明

本项目与腾讯、QQ、大饼变声器（Dubbing）均无关联，仅为个人使用的音频路由工具。
请在遵守相关软件许可与平台规则的前提下使用；因使用本工具产生的任何后果由使用者自行承担。
