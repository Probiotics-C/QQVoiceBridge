# 更新日志

## v1.0.0 · 2026-11-28

首个发布版本。

### 功能

- **两种声音来源**：大饼虚拟麦克风（`Dubbing Microphone`）/ 任意播放设备的 WASAPI 环回采集
- **可选转接**：把采集到的声音再渲染到指定播放设备（虚拟声卡或物理输出），带环形缓冲与线性重采样
- **一键切换系统默认麦克风**：`IPolicyConfig::SetDefaultEndpoint`，同时覆盖 默认 / 通信 / 多媒体 三个角色
- **一键启用 / 禁用「立体声混音」**：`IPolicyConfig::SetEndpointVisibility`
- **实时 dBFS 电平与峰值保持**、**5 秒自检录音**（存桌面 WAV 并回放）、增益 −12~+24 dB、耳机监听
- 深色界面，DPI 自适应；快捷键 F5 开始/停止、F6 设 QQ 麦克风、F7 自检
- 命令行诊断：`--probe`、`--stats`、`--set-mic`、`--enable-mix`、`--disable-mix`、`--bridgetest`、`--recordtest`、`--tone`

### 实现

- 全部手写 WASAPI / COM 互操作，不依赖 NAudio 等第三方库
- 内部统一 48 kHz / 2ch / float32 管线，支持 PCM 8/16/24/32、float32、`WAVEFORMATEXTENSIBLE`
- 渲染侧使用 `AUTOCONVERTPCM | SRC_DEFAULT_QUALITY`，失败时退回设备 mix format 自行转换

### 已知限制

- QQ 单条语音消息约 60 秒上限，程序不代按键，仍需手动按住语音按钮
- 切换默认麦克风后需要重新进入 QQ 语音界面（或重启 QQ）
- 「立体声混音」方案会把系统所有播放声音一起录进去

### 实测环境

Windows 11 · Realtek ALC · 大饼虚拟声卡 `Dubbing Virtual Device`
播放测试音到 `Dubbing Speaker` 后 `Dubbing Microphone` 同电平收到（−13.3 dBFS），
桥接与录音链路均通过。
