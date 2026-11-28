using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using QQVoiceBridge.Audio;

namespace QQVoiceBridge;

internal sealed class MainForm : Form
{
    private const int ContentW = 1024;
    private const int ContentH = 764;

    private readonly Bridge _bridge = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 60 };
    private Panel _content;

    private List<AudioDevice> _renders = new();
    private List<AudioDevice> _captures = new();

    private StatusLight _stDubbing, _stMix, _stQQ;

    private RadioChoice _rbSrcMic, _rbSrcLoop;
    private ComboBox _cboSrc;
    private FlatButton _btnRefresh;

    private RadioChoice _rbTgtNone, _rbTgtPlay;
    private ComboBox _cboTgt;
    private RadioChoice _chkMonitor;
    private ComboBox _cboMon;

    private FlatButton _btnStart, _btnStop;
    private TrackBar _tbGain;
    private Label _lblGainVal;
    private Meter _meterSrc, _meterDst;
    private Label _lblStatus;

    private Label _lblDefMic;
    private FlatButton _btnMicSrc, _btnMicMix, _btnEnableMix, _btnSound;

    private FlatButton _btnRecTest, _btnPlay;
    private Label _lblRecInfo;
    private RichTextBox _rtbGuide;
    private TextBox _txtLog;

    private string _lastWav;
    private bool _recordingUi;
    private float _maxPeakDuringRec;
    private int _diagTick;

    public MainForm()
    {
        Text = "变声 → QQ 语音消息 · 桥接器";
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Theme.Bg;
        ForeColor = Theme.Text;
        Font = Theme.Ui(9f);
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        BuildUi();

        ScaleTree(_content, Theme.Scale);
        _content.Size = new Size(Theme.S(ContentW), Theme.S(ContentH));
        ClientSize = new Size(Theme.S(ContentW), Theme.S(ContentH));
        MinimumSize = new Size(Theme.S(900), Theme.S(620));

        _timer.Tick += Timer_Tick;
        _bridge.Log += s => Log(s);

        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            switch (e.KeyCode)
            {
                case Keys.F5:
                    if (_bridge.Running) StopBridge();
                    else BtnStart_Click(null, EventArgs.Empty);
                    e.Handled = true;
                    break;
                case Keys.F6:
                    BtnMicSrc_Click(null, EventArgs.Empty);
                    e.Handled = true;
                    break;
                case Keys.F7:
                    _ = RunSelfTestAsync();
                    e.Handled = true;
                    break;
            }
        };

        Load += (_, _) =>
        {
            RefreshDevices();
            Log("程序已启动。选好来源 → 点「开始」→ 看电平条 → 点「设为来源设备」→ 在 QQ 里按住语音键说话。");
            _timer.Start();
        };
        FormClosing += (_, _) =>
        {
            _timer.Stop();
            try { _bridge.Dispose(); } catch { }
        };
    }

    private static Color CardBg() => Theme.Card;

    /// <summary>按 DPI 缩放系数递归缩放整个界面（无设计器时的替代方案）。</summary>
    private static void ScaleTree(Control parent, float f)
    {
        if (Math.Abs(f - 1f) < 0.001f) return;
        foreach (Control c in parent.Controls)
        {
            c.Bounds = new Rectangle(
                (int)Math.Round(c.Left * f), (int)Math.Round(c.Top * f),
                (int)Math.Round(c.Width * f), (int)Math.Round(c.Height * f));
            ScaleTree(c, f);
        }
    }

    // ------------------------------------------------------------------ UI
    private void BuildUi()
    {
        var scroll = new Panel
        {
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Theme.Bg,
            Padding = new Padding(0)
        };
        Controls.Add(scroll);

        _content = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(ContentW, ContentH),
            BackColor = Theme.Bg
        };
        scroll.Controls.Add(_content);

        _content.Controls.Add(new Label
        {
            Text = "变声 → QQ 语音消息",
            Font = Theme.Ui(15f, FontStyle.Bold),
            ForeColor = Theme.Text,
            AutoSize = true,
            Location = new Point(20, 6)
        });

        _content.Controls.Add(new Label
        {
            Text = "把大饼变声器的变声结果送进 QQ 语音消息 · 纯本地音频路由，不注入任何进程、不联网",
            Font = Theme.Ui(9f),
            ForeColor = Theme.Sub,
            AutoSize = true,
            Location = new Point(22, 40)
        });

        _stDubbing = new StatusLight { Label = "大饼虚拟声卡", Location = new Point(22, 64), Width = 216 };
        _stMix = new StatusLight { Label = "立体声混音", Location = new Point(244, 64), Width = 216 };
        _stQQ = new StatusLight { Label = "QQ 进程", Location = new Point(466, 64), Width = 150 };
        _content.Controls.Add(_stDubbing);
        _content.Controls.Add(_stMix);
        _content.Controls.Add(_stQQ);

        // ---------------- ① 声音来源 ----------------
        var cardSrc = new Card { Title = "① 声音来源（变声结果在哪）", Location = new Point(20, 92), Size = new Size(580, 116) };
        _content.Controls.Add(cardSrc);

        _rbSrcMic = new RadioChoice
        {
            Text = "变声麦克风 —— 大饼虚拟声卡（推荐，延迟最低）",
            Location = new Point(16, 34),
            Width = 540,
            Group = "src",
            Checked = true
        };
        _rbSrcMic.CheckedChanged += (_, _) => { if (_rbSrcMic.Checked) FillSrcCombo(); };
        cardSrc.Controls.Add(_rbSrcMic);

        _rbSrcLoop = new RadioChoice
        {
            Text = "播放设备回环 —— 抓取某个播放设备正在输出的声音",
            Location = new Point(16, 56),
            Width = 540,
            Group = "src"
        };
        _rbSrcLoop.CheckedChanged += (_, _) => { if (_rbSrcLoop.Checked) FillSrcCombo(); };
        cardSrc.Controls.Add(_rbSrcLoop);

        _cboSrc = new ComboBox
        {
            Location = new Point(16, 80),
            Width = 494,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.CardAlt,
            ForeColor = Theme.Text
        };
        cardSrc.Controls.Add(_cboSrc);

        _btnRefresh = new FlatButton { Text = "刷新", Location = new Point(518, 78), Size = new Size(46, 26) };
        _btnRefresh.Click += (_, _) => RefreshDevices();
        cardSrc.Controls.Add(_btnRefresh);

        // ---------------- ② 目标与监听 ----------------
        var cardTgt = new Card { Title = "② 目标与监听（可选）", Location = new Point(20, 216), Size = new Size(580, 116) };
        _content.Controls.Add(cardTgt);

        _rbTgtNone = new RadioChoice
        {
            Text = "不转接（方案 A · 推荐）",
            Location = new Point(16, 34),
            Width = 300,
            Group = "tgt",
            Checked = true
        };
        _rbTgtNone.CheckedChanged += (_, _) => UpdateTargetEnabled();
        cardTgt.Controls.Add(_rbTgtNone);

        _rbTgtPlay = new RadioChoice
        {
            Text = "转接到播放设备（方案 B）",
            Location = new Point(16, 56),
            Width = 300,
            Group = "tgt"
        };
        _rbTgtPlay.CheckedChanged += (_, _) => UpdateTargetEnabled();
        cardTgt.Controls.Add(_rbTgtPlay);

        _cboTgt = new ComboBox
        {
            Location = new Point(16, 80),
            Width = 290,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.CardAlt,
            ForeColor = Theme.Text,
            Enabled = false
        };
        cardTgt.Controls.Add(_cboTgt);

        _chkMonitor = new RadioChoice
        {
            Text = "耳机监听",
            Location = new Point(330, 56),
            Width = 234,
            Square = true
        };
        _chkMonitor.CheckedChanged += (_, _) => _cboMon.Enabled = _chkMonitor.Checked;
        cardTgt.Controls.Add(_chkMonitor);
        _chkMonitor.BringToFront();

        _cboMon = new ComboBox
        {
            Location = new Point(330, 80),
            Width = 234,
            DropDownStyle = ComboBoxStyle.DropDownList,
            FlatStyle = FlatStyle.Flat,
            BackColor = Theme.CardAlt,
            ForeColor = Theme.Text,
            Enabled = false
        };
        cardTgt.Controls.Add(_cboMon);

        // ---------------- ③ 运行 ----------------
        var cardRun = new Card { Title = "③ 运行", Location = new Point(20, 340), Size = new Size(580, 216) };
        _content.Controls.Add(cardRun);

        _btnStart = new FlatButton { Text = "▶ 开始", Primary = true, Location = new Point(16, 36), Size = new Size(108, 32) };
        _btnStart.Click += BtnStart_Click;
        cardRun.Controls.Add(_btnStart);

        _btnStop = new FlatButton { Text = "■ 停止", Location = new Point(132, 36), Size = new Size(92, 32), Enabled = false };
        _btnStop.Click += (_, _) => StopBridge();
        cardRun.Controls.Add(_btnStop);

        cardRun.Controls.Add(new Label
        {
            Text = "增益",
            Location = new Point(240, 40),
            AutoSize = true,
            ForeColor = Theme.Sub
        });

        _tbGain = new TrackBar
        {
            Minimum = -120,
            Maximum = 240,
            Value = 0,
            TickFrequency = 30,
            SmallChange = 5,
            LargeChange = 30,
            Location = new Point(282, 32),
            Width = 200,
            Height = 32,
            BackColor = Theme.Card
        };
        _tbGain.ValueChanged += (_, _) =>
        {
            double db = _tbGain.Value / 10.0;
            _lblGainVal.Text = $"{db:+0.0;-0.0;0.0} dB";
        };
        cardRun.Controls.Add(_tbGain);

        _lblGainVal = new Label
        {
            Text = "0.0 dB",
            Location = new Point(486, 40),
            Width = 80,
            ForeColor = Theme.Text
        };
        cardRun.Controls.Add(_lblGainVal);

        _meterSrc = new Meter
        {
            Caption = "来源电平（这就是 QQ 会听到的声音）",
            Location = new Point(16, 74),
            Width = 548,
            Height = 44
        };
        cardRun.Controls.Add(_meterSrc);

        _meterDst = new Meter
        {
            Caption = "输出电平（转接到的目标设备）",
            Location = new Point(16, 124),
            Width = 548,
            Height = 44
        };
        cardRun.Controls.Add(_meterDst);

        _lblStatus = new Label
        {
            Text = "未运行",
            Location = new Point(16, 176),
            Width = 548,
            ForeColor = Theme.Sub
        };
        cardRun.Controls.Add(_lblStatus);

        // ---------------- ④ QQ 麦克风 ----------------
        var cardMic = new Card { Title = "④ QQ 麦克风", Location = new Point(616, 92), Size = new Size(388, 180) };
        _content.Controls.Add(cardMic);

        _lblDefMic = new Label
        {
            Location = new Point(16, 32),
            Size = new Size(354, 38),
            ForeColor = Theme.Text,
            Text = "系统默认麦克风：读取中…"
        };
        cardMic.Controls.Add(_lblDefMic);

        _btnMicSrc = new FlatButton { Text = "设为来源设备", Primary = true, Location = new Point(16, 74), Size = new Size(164, 32) };
        _btnMicSrc.Click += BtnMicSrc_Click;
        cardMic.Controls.Add(_btnMicSrc);

        _btnMicMix = new FlatButton { Text = "设为立体声混音", Location = new Point(192, 74), Size = new Size(164, 32) };
        _btnMicMix.Click += (_, _) => SetMicToStereoMix();
        cardMic.Controls.Add(_btnMicMix);

        _btnEnableMix = new FlatButton { Text = "启用立体声混音", Location = new Point(16, 112), Size = new Size(164, 32) };
        _btnEnableMix.Click += BtnEnableMix_Click;
        cardMic.Controls.Add(_btnEnableMix);

        _btnSound = new FlatButton { Text = "打开声音设置", Location = new Point(192, 112), Size = new Size(164, 32) };
        _btnSound.Click += (_, _) => OpenSoundSettings();
        cardMic.Controls.Add(_btnSound);

        cardMic.Controls.Add(new Label
        {
            Text = "切换默认设备后，退出 QQ 语音界面再重新打开才生效。",
            Location = new Point(16, 150),
            Size = new Size(354, 22),
            ForeColor = Theme.Sub
        });

        // ---------------- ⑤ 自检 ----------------
        var cardTest = new Card { Title = "⑤ 自检（确认 QQ 能收到声音）", Location = new Point(616, 280), Size = new Size(388, 124) };
        _content.Controls.Add(cardTest);

        _btnRecTest = new FlatButton { Text = "录制 5 秒", Location = new Point(16, 34), Size = new Size(164, 32) };
        _btnRecTest.Click += async (_, _) => await RunSelfTestAsync();
        cardTest.Controls.Add(_btnRecTest);

        _btnPlay = new FlatButton { Text = "▶ 播放录音", Location = new Point(192, 34), Size = new Size(164, 32), Enabled = false };
        _btnPlay.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_lastWav) && File.Exists(_lastWav)) WavFile.Play(_lastWav);
        };
        cardTest.Controls.Add(_btnPlay);

        _lblRecInfo = new Label
        {
            Location = new Point(16, 70),
            Size = new Size(354, 46),
            ForeColor = Theme.Sub,
            Text = "录制时请在大饼变声器里说话，程序会记录它实际送出的声音。"
        };
        cardTest.Controls.Add(_lblRecInfo);

        // ---------------- 使用说明 ----------------
        var cardGuide = new Card { Title = "使用说明", Location = new Point(616, 412), Size = new Size(388, 332) };
        _content.Controls.Add(cardGuide);

        _rtbGuide = new RichTextBox
        {
            Location = new Point(14, 32),
            Size = new Size(360, 288),
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Card,
            ForeColor = Theme.Text,
            ReadOnly = true,
            ScrollBars = RichTextBoxScrollBars.Vertical,
            Font = Theme.Ui(9f),
            DetectUrls = false,
            Text = GuideText()
        };
        cardGuide.Controls.Add(_rtbGuide);

        // ---------------- 日志 ----------------
        var cardLog = new Card { Title = "运行日志", Location = new Point(20, 564), Size = new Size(580, 180) };
        _content.Controls.Add(cardLog);

        _txtLog = new TextBox
        {
            Location = new Point(14, 32),
            Size = new Size(552, 136),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BorderStyle = BorderStyle.None,
            BackColor = Theme.Card,
            ForeColor = Theme.Sub,
            Font = new Font("Consolas", 8.5f)
        };
        cardLog.Controls.Add(_txtLog);
    }

    private static string GuideText() => string.Join("\r\n", new[]
    {
        "【方案 A · 推荐】大饼虚拟声卡直连",
        "1. 打开大饼变声器，把它自己的「输出设备」选成",
        "     Dubbing Speaker（Dubbing Virtual Device）。",
        "2. 本程序「① 声音来源」保持「变声麦克风」，下拉选",
        "     Dubbing Microphone。",
        "3. 点「▶ 开始」，对着麦克风说话，看来源电平条跳动。",
        "4. 点「④ 设为来源设备」，把系统（QQ）麦克风切成",
        "     Dubbing Microphone。",
        "5. QQ 聊天窗口按住语音按钮说话，松手发送。",
        "",
        "【方案 B · 备用】变声只出现在物理扬声器时",
        "1. 「① 声音来源」选「播放设备回环」→ 大饼实际输出",
        "     的那个设备。",
        "2. 点「启用立体声混音」（只需一次），再点",
        "     「设为立体声混音」，让 QQ 用混音当麦克风。",
        "3. 若希望声音进入大饼虚拟麦克风：勾选「转接到播放",
        "     设备」并选 Dubbing Speaker，麦克风仍设成",
        "     Dubbing Microphone。",
        "",
        "【注意事项】",
        "· 快捷键：F5 开始/停止，F6 设为 QQ 麦克风，F7 自检",
        "· 设备不要静音，静音会让混音/回环一起变无声。",
        "· 同一时间只让一个程序占用麦克风，避免冲突。",
        "· 只想听效果：勾「耳机监听」选耳机输出。",
        "· QQ 单条语音约 60 秒上限，说完及时松手。",
        "· 本程序不修改 QQ、不注入进程，只做系统级音频",
        "   路由；退出程序不会留下任何后台服务。"
    });

    // ------------------------------------------------------------------ 设备
    private void RefreshDevices()
    {
        try
        {
            _renders = Devices.List(EDataFlow.Render, false);
            _captures = Devices.List(EDataFlow.Capture, false);
        }
        catch (Exception ex)
        {
            Log("枚举设备失败：" + ex.Message);
            return;
        }

        FillSrcCombo();
        FillTgtCombo();
        FillMonCombo();
        UpdateDefaultMicLabel();
        UpdateDiagnostics();
        Log($"设备已刷新：播放 {_renders.Count} 个 / 录音 {_captures.Count} 个（仅活动设备）");
    }

    private void FillSrcCombo()
    {
        bool mic = _rbSrcMic.Checked;
        var list = mic ? _captures : _renders;
        _cboSrc.BeginUpdate();
        _cboSrc.Items.Clear();
        foreach (var d in list) _cboSrc.Items.Add(d);

        int idx = list.FindIndex(d => d.IsDubbing);
        if (idx < 0)
        {
            var def = Devices.GetDefault(mic ? EDataFlow.Capture : EDataFlow.Render, ERole.Console);
            idx = list.FindIndex(d => d.Id == def?.Id);
        }
        if (idx < 0 && list.Count > 0) idx = 0;
        if (idx >= 0) _cboSrc.SelectedIndex = idx;
        _cboSrc.EndUpdate();
    }

    private void FillTgtCombo()
    {
        _cboTgt.BeginUpdate();
        _cboTgt.Items.Clear();
        foreach (var d in _renders) _cboTgt.Items.Add(d);
        int idx = _renders.FindIndex(d => d.IsDubbing && d.Name.Contains("Speaker", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = _renders.FindIndex(d => !d.IsVirtual);
        if (idx >= 0) _cboTgt.SelectedIndex = idx;
        _cboTgt.EndUpdate();
    }

    private void FillMonCombo()
    {
        _cboMon.BeginUpdate();
        _cboMon.Items.Clear();
        foreach (var d in _renders) _cboMon.Items.Add(d);
        int idx = _renders.FindIndex(d =>
            d.Name.Contains("耳机") || d.Name.Contains("Headphone", StringComparison.OrdinalIgnoreCase));
        if (idx < 0) idx = _renders.FindIndex(d => !d.IsVirtual);
        if (idx >= 0) _cboMon.SelectedIndex = idx;
        _cboMon.EndUpdate();
    }

    private void UpdateTargetEnabled() => _cboTgt.Enabled = _rbTgtPlay.Checked;

    private void UpdateDefaultMicLabel()
    {
        try
        {
            var comm = Devices.GetDefault(EDataFlow.Capture, ERole.Communications);
            var cons = Devices.GetDefault(EDataFlow.Capture, ERole.Console);
            _lblDefMic.Text = comm?.Id == cons?.Id
                ? $"系统默认麦克风：{comm?.Display}"
                : $"默认麦克风（通信）：{comm?.Display}\r\n默认麦克风（一般）：{cons?.Display}";
        }
        catch (Exception ex)
        {
            _lblDefMic.Text = "读取默认麦克风失败：" + ex.Message;
        }
    }

    private void UpdateDiagnostics()
    {
        bool dubbing = _renders.Any(d => d.IsDubbing) || _captures.Any(d => d.IsDubbing);
        _stDubbing.Set(dubbing ? Theme.Ok : Theme.Err, dubbing ? "已就绪" : "未找到");

        AudioDevice mix = null;
        try { mix = FindStereoMix(); } catch { }
        if (mix == null) _stMix.Set(Theme.Warn, "不存在");
        else if (mix.IsActive) _stMix.Set(Theme.Ok, "已启用");
        else _stMix.Set(Theme.Warn, "被禁用");

        bool qq = Process.GetProcessesByName("QQ").Length > 0 || Process.GetProcessesByName("QQNT").Length > 0;
        _stQQ.Set(qq ? Theme.Ok : Theme.Sub, qq ? "运行中" : "未运行");
    }

    private AudioDevice FindStereoMix()
    {
        try
        {
            return Devices.List(EDataFlow.Capture, true).Find(d =>
                d.Name.Contains("立体声混音") || d.Name.Contains("Stereo Mix", StringComparison.OrdinalIgnoreCase));
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------ 桥接
    private void BtnStart_Click(object sender, EventArgs e)
    {
        if (_bridge.Running) return;

        var src = _cboSrc.SelectedItem as AudioDevice;
        if (src == null)
        {
            MessageBox.Show(this, "请先选择声音来源设备。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var opt = new BridgeOptions
        {
            SourceId = src.Id,
            SourceIsLoopback = _rbSrcLoop.Checked,
            Gain = (float)Math.Pow(10, _tbGain.Value / 200.0)   // 0.1dB 单位 → 线性
        };

        if (_rbTgtPlay.Checked)
        {
            if (!(_cboTgt.SelectedItem is AudioDevice tgt))
            {
                MessageBox.Show(this, "已选「转接到播放设备」，但没有选目标设备。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            opt.TargetId = tgt.Id;
        }

        if (_chkMonitor.Checked && _cboMon.SelectedItem is AudioDevice mon) opt.MonitorId = mon.Id;

        try
        {
            _bridge.Start(opt);
        }
        catch (Exception ex)
        {
            Log("启动失败：" + ex.Message);
            MessageBox.Show(this, "启动失败：\r\n" + ex.Message, "出错了", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _btnStart.Enabled = false;
        _btnStop.Enabled = true;
        _lblStatus.ForeColor = Theme.Ok;
        _lblStatus.Text = "运行中 · " + _bridge.SourceDescription +
                          (_bridge.TargetDescription.Length > 0 ? " → " + _bridge.TargetDescription : "");
    }

    private void StopBridge()
    {
        try { _bridge.Stop(); } catch { }
        _btnStart.Enabled = true;
        _btnStop.Enabled = false;
        _lblStatus.ForeColor = Theme.Sub;
        _lblStatus.Text = "已停止";
        _meterSrc.Reset();
        _meterDst.Reset();
        Log("已停止。");
    }

    private void Timer_Tick(object sender, EventArgs e)
    {
        if (_bridge.Running)
        {
            float sp = _bridge.SourcePeak;
            _meterSrc.SetLevel(sp);
            _meterDst.SetLevel(_bridge.TargetPeak);
            if (_recordingUi)
            {
                if (sp > _maxPeakDuringRec) _maxPeakDuringRec = sp;
                _lblRecInfo.Text = $"录制中… 还需约 {Math.Max(0, 5 - _bridge.RecordedSeconds)} 秒，请现在说话。";
            }
        }
        else
        {
            _meterSrc.Reset();
            _meterDst.Reset();
        }

        if (++_diagTick % 30 == 0) UpdateDiagnostics();
    }

    // ------------------------------------------------------------------ 麦克风切换
    private void BtnMicSrc_Click(object sender, EventArgs e)
    {
        if (!(_cboSrc.SelectedItem is AudioDevice src))
        {
            Log("没有选中来源设备。");
            return;
        }

        if (_rbSrcLoop.Checked)
        {
            MessageBox.Show(this,
                "当前来源是「播放设备回环」，它不是录音设备，QQ 无法把它当麦克风。\r\n\r\n" +
                "· 物理扬声器回环 → 点「设为立体声混音」\r\n" +
                "· 大饼虚拟声卡   → 先把「① 声音来源」改选「变声麦克风」再点本按钮",
                "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (Devices.SetDefaultEndpoint(src.Id, out string err))
        {
            Log("已把系统默认麦克风设为：" + src.Display);
            UpdateDefaultMicLabel();
            MessageBox.Show(this,
                "已把默认麦克风设为：\r\n" + src.Display + "\r\n\r\n" +
                "在 QQ 里退出语音界面再重新打开（或重启 QQ），然后按住语音键说话即可。",
                "设置成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            Log("设置默认麦克风失败：" + err);
            MessageBox.Show(this, "设置失败：" + err + "\r\n可以点「打开声音设置」手动选择录音设备。",
                "设置失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void BtnEnableMix_Click(object sender, EventArgs e)
    {
        var mix = FindStereoMix();
        if (mix == null)
        {
            Log("系统里没有「立体声混音」设备。");
            MessageBox.Show(this,
                "这块声卡没有提供「立体声混音」设备。\r\n用方案 A（大饼虚拟声卡直连）即可，不需要它。",
                "不可用", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (mix.IsActive)
        {
            Log("立体声混音已经是启用状态。");
            RefreshDevices();
            return;
        }

        if (Devices.SetEndpointVisible(mix.Id, true, out string err))
        {
            Log("已启用立体声混音。");
            System.Threading.Thread.Sleep(400);
            RefreshDevices();
            MessageBox.Show(this, "已启用「立体声混音」。\r\n现在可以点「设为立体声混音」。",
                "完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            Log("启用立体声混音失败：" + err);
            MessageBox.Show(this,
                "自动启用失败：" + err + "\r\n\r\n手动：右键音量图标 → 声音设置 → 更多声音设置 → 录制 → " +
                "右键空白处「显示禁用的设备」→ 右键立体声混音 → 启用。",
                "需要手动操作", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            OpenSoundSettings();
        }
    }

    private void SetMicToStereoMix()
    {
        var mix = FindStereoMix();
        if (mix == null)
        {
            MessageBox.Show(this, "没有找到「立体声混音」设备。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!mix.IsActive)
        {
            if (!Devices.SetEndpointVisible(mix.Id, true, out string err))
            {
                Log("启用立体声混音失败：" + err);
                MessageBox.Show(this, "启用立体声混音失败：" + err, "失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            System.Threading.Thread.Sleep(400);
            mix = FindStereoMix();
            if (mix == null) return;
        }

        if (Devices.SetDefaultEndpoint(mix.Id, out string err2))
        {
            Log("已把系统默认麦克风设为：立体声混音");
            UpdateDefaultMicLabel();
            RefreshDevices();
            MessageBox.Show(this,
                "已把默认麦克风设为「立体声混音」。\r\n\r\n" +
                "注意：它会把系统所有播放声音都录进去（游戏、音乐也算），" +
                "所以要保证变声后的声音确实在扬声器里播放。",
                "设置成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else
        {
            Log("设置失败：" + err2);
            MessageBox.Show(this, "设置失败：" + err2, "失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OpenSoundSettings()
    {
        try { Process.Start(new ProcessStartInfo("mmsys.cpl") { UseShellExecute = true }); }
        catch
        {
            try { Process.Start(new ProcessStartInfo("control") { UseShellExecute = true, Arguments = "mmsys.cpl" }); }
            catch (Exception ex) { Log("打开声音设置失败：" + ex.Message); }
        }
    }

    // ------------------------------------------------------------------ 自检
    private async Task RunSelfTestAsync()
    {
        if (!_bridge.Running) BtnStart_Click(null, EventArgs.Empty);
        if (!_bridge.Running) return;

        _btnRecTest.Enabled = false;
        _recordingUi = true;
        _maxPeakDuringRec = 0;
        _bridge.StartRecording(20);

        for (int i = 0; i < 50; i++) await Task.Delay(100);

        byte[] wav = _bridge.StopRecording();
        _recordingUi = false;
        _btnRecTest.Enabled = true;

        double db = WavFile.ToDb(_maxPeakDuringRec);
        if (db < -45)
        {
            _lblRecInfo.ForeColor = Theme.Warn;
            _lblRecInfo.Text = $"没检测到声音（峰值 {db:0} dBFS）。\r\n请确认大饼变声器正在输出，且来源设备选对了。";
            Log("自检：没有检测到声音。");
            return;
        }

        try
        {
            string dir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            _lastWav = Path.Combine(dir, $"变声自检_{DateTime.Now:yyyyMMdd_HHmmss}.wav");
            File.WriteAllBytes(_lastWav, wav);
            _btnPlay.Enabled = true;
            _lblRecInfo.ForeColor = Theme.Ok;
            _lblRecInfo.Text = $"峰值 {db:0.0} dBFS · 已保存到桌面：\r\n{Path.GetFileName(_lastWav)}";
            Log("自检录音已保存：" + _lastWav);
        }
        catch (Exception ex)
        {
            _lblRecInfo.ForeColor = Theme.Err;
            _lblRecInfo.Text = "保存失败：" + ex.Message;
            Log("保存录音失败：" + ex.Message);
        }
    }

    // ------------------------------------------------------------------ 日志
    private void Log(string s)
    {
        if (_txtLog == null) return;
        if (_txtLog.Lines.Length > 200)
            _txtLog.Lines = _txtLog.Lines.Skip(100).ToArray();
        _txtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {s}{Environment.NewLine}");
    }
}
