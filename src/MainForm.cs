using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace SevenNote
{
    public sealed class AppSettings
    {
        public string Mapping = "ASDFJKL";
        public decimal Bpm = 135, DefaultBeats = 1, Countdown = 3, TapMs = 65, Repeats = 1;
        public int Mode;
        public bool Sustain, Guard = true, Infinite, Record = true, KeyDetails, AutoSave = true;
        public bool MiniAuto = true, MiniPinned = true, MiniPass, MiniRemember = true, HasPosition;
        public int MiniOpacity = 95, MiniX, MiniY;
        public string LastTarget = "";
    }
    public sealed class PreviewOutput : IOutput
    {
        public void Down(char key) { }
        public void Up(char key) { }
        public void Validate() { }
        public void ReleaseAll() { }
        public void Dispose() { }
    }
    public sealed partial class MainForm : Form
    {
        public const string Version = "0.3.0";
        static readonly Color Accent = Color.FromArgb(201, 30, 82), Pink = Color.FromArgb(252, 237, 243), Rail = Color.FromArgb(245, 245, 249), Ink = Color.FromArgb(39, 40, 49), Muted = Color.FromArgb(109, 112, 130), Line = Color.FromArgb(226, 227, 236);
        readonly Panel main = new Panel(), sidebar = new Panel();
        readonly Dictionary<string, Panel> pages = new Dictionary<string, Panel>();
        readonly Dictionary<string, Button> nav = new Dictionary<string, Button>();
        readonly ComboBox targets = new ComboBox(), mode = new ComboBox();
        readonly TextBox scoreText = new TextBox(), logText = new TextBox();
        readonly Label scoreInfo = new Label(), recognitionInfo = new Label(), hotkeyInfo = new Label();
        readonly Performance performance = new Performance();
        readonly System.Windows.Forms.Timer displayTimer = new System.Windows.Forms.Timer();
        MusicView dashboard;
        MiniPlayer mini;
        Button showMini;
        string StatusText
        {
            set { performance.State = value; RefreshViews(); }
        }
        readonly TextBox tempoDisplay = new TextBox { ReadOnly = true, TabStop = false };
        Label tempoLabel;
        readonly NumericUpDown bpm = new NumericUpDown(), defaultBeats = new NumericUpDown(), countdown = new NumericUpDown(), tapMs = new NumericUpDown(), repeats = new NumericUpDown();
        readonly CheckBox sustain = new CheckBox(), guard = new CheckBox(), preview = new CheckBox();
        readonly List<Control> locked = new List<Control>();
        readonly TextBox[] mappingFields = new TextBox[7];
        readonly Playback player = new Playback();
        readonly PictureBox picture = new PictureBox();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly string dataPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SevenNotePlayer");
        readonly SongList songs = new SongList(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "scores"));
        readonly ComboBox songPicker = new ComboBox();
        readonly CheckBox infinite = new CheckBox();
        readonly Label loopStatus = new Label(), songLabel = new Label();
        string scoreTitle = "编辑器乐谱", activeMapping;
        bool loadingSong, scoreEdited, runActive;
        volatile bool testRun;
        Button startButton, pauseButton, stopButton, refreshButton;
        Bitmap shot;
        Point[] calibration;
        Size calibrationSize;
        Target calibrationTarget, shotTarget, playTarget;
        Point[] playPoints;
        ButtonRecognizer recognizer;
        bool manual, closing, previewRun;
        int monitorBusy, failures;
        long runId;
        DateTime monitorStarted, lastMonitor = DateTime.MinValue;
        readonly bool designOnly;
        AppSettings settings;
        public MainForm(bool designPreview)
        {
            Text = "七音演奏助手  " + Version;
            ClientSize = new Size(1180, 770); MinimumSize = new Size(1080, 740);
            StartPosition = FormStartPosition.CenterScreen; BackColor = Color.White;
            Font = new Font(Native.IsWindows ? "Microsoft YaHei UI" : "Noto Sans CJK SC", 9.5f);
            AutoScaleMode = AutoScaleMode.None;
            Icon = SystemIcons.Application;
            designOnly = designPreview;
            settings = designOnly ? new AppSettings() : LoadSettings();
            mini = new MiniPlayer(performance, HideMini);
            displayTimer.Interval = 30;
            displayTimer.Tick += delegate
            {
                if (!runActive || player.Paused || performance.Score == null) return;
                performance.Seek(player.RoundSeconds);
                RefreshViews();
            };
            BuildShell(); BuildRun(); BuildScore(); BuildVision(); BuildSettings(); BuildLog(); BuildTest();
            InitializeLogs(designPreview);
            ApplySettings();
            string template = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "keyboard.png");
            try { using (Bitmap b = new Bitmap(template)) recognizer = new ButtonRecognizer(b); }
            catch (Exception e) { Log("按钮参考模板载入失败：" + e.Message); }
            player.Log = delegate(string message) { if (testRun) Diagnostic(message); else Log(message); };
            player.RoundStarted = delegate(long round)
            {
                UI(delegate { loopStatus.Text = testRun ? "三音测试 · 单次" : "第 " + round + " / " + (infinite.Checked ? "∞" : repeats.Value.ToString("0")) + " 遍"; });
            };
            player.KeyEvent = delegate(char key, bool up)
            {
                UI(delegate
                {
                    performance.Key = up || player.Paused ? -1 : ScoreParser.DefaultKeys.IndexOf(key);
                    RefreshViews();
                });
                if (!testRun && writeDetails && writeLog)
                {
                    int index = ScoreParser.DefaultKeys.IndexOf(key);
                    Log((previewRun ? "预览 " : "") + activeMapping[index] + (up ? " 松开" : " 按下") + " · 音符 " + (index + 1));
                }
            };
            player.Progress = delegate(int index, Note note)
            {
                if (index != 0) return;
                UI(delegate
                {
                    performance.Seek(player.RoundSeconds);
                    if (!player.Paused) StatusText = PlaybackState();
                });
            };
            player.Finished = delegate
            {
                UI(delegate
                {
                    displayTimer.Stop();
                    performance.Seek(player.CompletedScore ? performance.Length : player.RoundSeconds);
                    performance.Key = -1;
                    runActive = false;
                    SetLocked(false);
                    if (testRun) FinishTest();
                    if (testRun || scoreText.Text != runText)
                    {
                        if (ValidateScore(false) == null) StatusText = "请检查乐谱";
                    }
                    else StatusText = player.CompletedScore ? "已完成" : "已停止";
                    pauseButton.Text = "暂停  F7";
                });
            };
            timer.Interval = 250; timer.Tick += Tick; timer.Start();
            tray.Text = "七音演奏助手"; tray.Icon = SystemIcons.Application; tray.Visible = true;
            ContextMenuStrip trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("打开主界面", null, delegate { Restore(); });
            trayMenu.Items.Add("显示／隐藏悬浮窗", null, delegate { ToggleMini(); });
            trayMenu.Items.Add("暂停／继续（F7）", null, delegate { TogglePause(); });
            trayMenu.Items.Add("停止（F8）", null, delegate { Stop(); });
            trayMenu.Items.Add("退出", null, delegate { Close(); });
            tray.ContextMenuStrip = trayMenu; tray.DoubleClick += delegate { Restore(); };
            Resize += delegate { if (WindowState == FormWindowState.Minimized) Hide(); };
            FormClosing += OnClosing;
            Shown += delegate
            {
                RefreshTargets(); RegisterKeys();
                Log("七音演奏助手 " + Version + " 已就绪。后台方式需在实际游戏中测试。");
                if (designPreview) LoadDesignPreview();
            };
            Navigate("运行");
        }
        void UI(Action action)
        {
            if (closing || IsDisposed || !IsHandleCreated) return;
            try { if (InvokeRequired) BeginInvoke(action); else action(); } catch (InvalidOperationException) { }
        }
        static Label Label(string text, int size, bool bold)
        {
            return new Label { Text = text, AutoSize = false, ForeColor = Ink, Font = new Font(Native.IsWindows ? "Microsoft YaHei UI" : "Noto Sans CJK SC", size, bold ? FontStyle.Bold : FontStyle.Regular), TextAlign = ContentAlignment.MiddleLeft };
        }
        static Button Button(string text, bool primary)
        {
            Button b = new Button { Text = text, Height = 38, Width = 110, FlatStyle = FlatStyle.Flat, BackColor = primary ? Accent : Color.White, ForeColor = primary ? Color.White : Ink, Cursor = Cursors.Hand, UseVisualStyleBackColor = false };
            b.FlatAppearance.BorderColor = primary ? Accent : Line; b.FlatAppearance.BorderSize = 1;
            return b;
        }
        static void Numeric(NumericUpDown n, decimal min, decimal max, decimal value, int decimals)
        {
            n.Minimum = min; n.Maximum = max; n.DecimalPlaces = decimals; n.Increment = decimals > 0 ? 0.25m : 1m; n.Value = value; n.Width = 110; n.Height = 30;
        }
        void BuildShell()
        {
            Panel title = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.White };
            Label logo = Label("♪  七音演奏助手", 16, true); logo.SetBounds(20, 4, 380, 46); title.Controls.Add(logo);
            Label build = Label("桌面版  " + Version, 9, false); build.ForeColor = Muted; build.SetBounds(940, 10, 180, 34); build.Anchor = AnchorStyles.Top | AnchorStyles.Right; title.Controls.Add(build);
            Controls.Add(title);
            Panel body = new Panel { Dock = DockStyle.Fill }; Controls.Add(body); body.BringToFront();
            sidebar.Dock = DockStyle.Left; sidebar.Width = 156; sidebar.BackColor = Rail; body.Controls.Add(sidebar);
            main.Dock = DockStyle.Fill; main.Padding = new Padding(28, 22, 28, 20); body.Controls.Add(main); main.BringToFront();
            string[] names = { "运行", "乐谱", "按钮识别", "日志", "测试", "设置" };
            string[] icons = { "▷", "♫", "◎", "≡", "♪", "⚙" };
            for (int i = 0; i < names.Length; i++)
            {
                string name = names[i]; Button b = Button(icons[i] + "  " + name, false); b.FlatAppearance.BorderSize = 0;
                b.TextAlign = ContentAlignment.MiddleLeft; b.Padding = new Padding(12, 0, 0, 0); b.SetBounds(9, 18 + i * 52, 138, 43);
                b.Click += delegate { Navigate(name); }; sidebar.Controls.Add(b); nav[name] = b;
            }
            Label foot = Label("Windows · 七音键盘\n最小化后留在托盘", 9, false); foot.ForeColor = Muted; foot.SetBounds(18, 610, 136, 68); foot.Anchor = AnchorStyles.Bottom | AnchorStyles.Left; sidebar.Controls.Add(foot);
        }
        Panel Page(string name, string subtitle)
        {
            Panel p = new Panel { Size = new Size(908, 674), Dock = DockStyle.Fill, BackColor = Color.White };
            Label title = Label(name, 22, true); title.SetBounds(0, 0, 640, 46); p.Controls.Add(title);
            Label sub = Label(subtitle, 9, false); sub.ForeColor = Muted; sub.SetBounds(0, 47, 940, 30); sub.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right; p.Controls.Add(sub);
            pages[name] = p; return p;
        }
        void Navigate(string name)
        {
            main.Controls.Clear(); main.Controls.Add(pages[name]);
            currentPage = name; RefreshLogView(true);
            if (name == "运行" && !runActive && scoreText.Text != runText && ValidateScore(false) == null)
                StatusText = "请检查乐谱";
            foreach (KeyValuePair<string, Button> item in nav)
            {
                item.Value.BackColor = item.Key == name ? Pink : Rail;
                item.Value.ForeColor = item.Key == name ? Accent : Muted;
                item.Value.Font = new Font(Font, item.Key == name ? FontStyle.Bold : FontStyle.Regular);
            }
        }
        void BuildRun()
        {
            Panel p = Page("运行", "选择窗口，确认乐器界面，再按节奏播放。F8 可随时停止并释放按键。");
            Label targetLabel = Label("目标窗口", 10, false); targetLabel.SetBounds(0, 94, 84, 34); p.Controls.Add(targetLabel);
            targets.DropDownStyle = ComboBoxStyle.DropDownList; targets.SetBounds(88, 95, 660, 34); targets.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            targets.SelectedIndexChanged += delegate { if (!player.Running) StatusText = "待启动"; }; p.Controls.Add(targets); locked.Add(targets);
            refreshButton = Button("刷新", false); refreshButton.SetBounds(764, 91, 144, 38); refreshButton.Anchor = AnchorStyles.Top | AnchorStyles.Right; refreshButton.Click += delegate { RefreshTargets(); }; p.Controls.Add(refreshButton); locked.Add(refreshButton);
            TableLayoutPanel columns = new TableLayoutPanel { Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right, Location = new Point(0, 152), Size = new Size(908, 520), ColumnCount = 2, RowCount = 1 };
            columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 61)); columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 39)); columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); p.Controls.Add(columns);
            Panel left = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0, 0, 20, 0) }; columns.Controls.Add(left, 0, 0);
            Label module = Label("自动演奏", 13, true); module.SetBounds(0, 0, 300, 34); left.Controls.Add(module);
            showMini = Button("显示悬浮窗", false);
            showMini.SetBounds(398, 0, 122, 33);
            showMini.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            showMini.Click += delegate { ToggleMini(); };
            left.Controls.Add(showMini);
            dashboard = new MusicView(performance, false);
            dashboard.SetBounds(0, 41, 520, 336);
            dashboard.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            left.Controls.Add(dashboard);
            startButton = Button("开始  F6", true); startButton.SetBounds(0, 382, 150, 38); startButton.Click += delegate { Start(false, null); }; left.Controls.Add(startButton);
            pauseButton = Button("暂停  F7", false); pauseButton.SetBounds(162, 382, 150, 38); pauseButton.Click += delegate { TogglePause(); }; left.Controls.Add(pauseButton);
            stopButton = Button("停止  F8", false); stopButton.SetBounds(324, 382, 150, 38); stopButton.Click += delegate { Stop(); }; left.Controls.Add(stopButton);
            Label loop = Label("单曲循环", 13, true); loop.SetBounds(0, 425, 160, 30); left.Controls.Add(loop);
            loopStatus.SetBounds(164, 427, 290, 28); loopStatus.ForeColor = Muted; left.Controls.Add(loopStatus);
            Label times = Label("总播放次数", 10, false); times.SetBounds(0, 457, 104, 30); left.Controls.Add(times);
            Numeric(repeats, 1, 99999, 1, 0); repeats.SetBounds(112, 458, 90, 30); left.Controls.Add(repeats); locked.Add(repeats);
            infinite.Text = "无限循环"; infinite.SetBounds(226, 456, 145, 32); left.Controls.Add(infinite); locked.Add(infinite);
            infinite.CheckedChanged += delegate { repeats.Enabled = !runActive && !infinite.Checked; };
            hotkeyInfo.SetBounds(0, 488, 473, 28); hotkeyInfo.ForeColor = Muted; hotkeyInfo.Text = "仅首遍倒计时，F8 停止。"; left.Controls.Add(hotkeyInfo);
            Panel right = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(14, 0, 0, 0) }; columns.Controls.Add(right, 1, 0);
            Label opts = Label("演奏设置", 13, true); opts.SetBounds(0, 0, 300, 34); right.Controls.Add(opts);
            mode.DropDownStyle = ComboBoxStyle.DropDownList; mode.Items.AddRange(new object[] { "前台按键 · 游戏保持焦点", "后台按键 · 兼容性待测试", "后台点击 · 兼容性待测试" }); mode.SelectedIndex = 0;
            AddField(right, "执行方式", mode, 52, true);
            Numeric(bpm, 20, 400, 135, 1); tempoLabel = AddField(right, "速度 BPM（手动）", bpm, 124, false);
            tempoDisplay.Bounds = bpm.Bounds; tempoDisplay.Visible = false; right.Controls.Add(tempoDisplay);
            bpm.ValueChanged += delegate { if (!runActive && scoreText.TextLength > 0) ValidateScore(false); };
            Numeric(defaultBeats, 0.03125m, 16, 1, 3); AddField(right, "未标时值：每音拍数", defaultBeats, 168, false);
            defaultBeats.ValueChanged += delegate { if (!runActive && scoreText.TextLength > 0) ValidateScore(false); };
            Numeric(countdown, 0, 30, 3, 0); AddField(right, "开始倒计时（秒）", countdown, 212, false);
            Numeric(tapMs, 10, 500, 65, 0); AddField(right, "短按时长（毫秒）", tapMs, 256, false);
            sustain.Text = "按音符时长持续按住"; sustain.SetBounds(0, 308, 330, 28); right.Controls.Add(sustain); locked.Add(sustain);
            guard.Text = "识别丢失时自动暂停"; guard.Checked = true; guard.SetBounds(0, 344, 330, 28); right.Controls.Add(guard); locked.Add(guard);
            preview.Text = "仅预览（不发送按键）"; preview.SetBounds(0, 380, 330, 28); right.Controls.Add(preview); locked.Add(preview);
            Label hint = Label("后台功能不抢占鼠标。\n游戏最小化时会停止。", 9, false); hint.ForeColor = Muted; hint.SetBounds(0, 422, 320, 58); right.Controls.Add(hint);
        }
        Label AddField(Panel parent, string text, Control input, int y, bool wide)
        {
            Label lab = Label(text, 9, false); lab.SetBounds(0, y, wide ? 310 : 194, 30); parent.Controls.Add(lab);
            input.Location = new Point(wide ? 0 : 200, wide ? y + 30 : y); input.Width = wide ? 310 : 110; parent.Controls.Add(input); locked.Add(input); return lab;
        }
        void BuildScore()
        {
            Panel p = Page("乐谱", "数字与字母可以混用；冒号后是拍数。没有标注拍数时，使用运行页的默认值。");
            Button import = Button("导入 TXT", false); import.SetBounds(0, 94, 126, 38); import.Click += ImportScore; p.Controls.Add(import);
            Button save = Button("保存 TXT", false); save.SetBounds(138, 94, 126, 38); save.Click += SaveScore; p.Controls.Add(save);
            Button check = Button("检查乐谱", true); check.SetBounds(276, 94, 126, 38); check.Click += delegate { ValidateScore(true); }; p.Controls.Add(check);
            Button sample = Button("载入开头示例", false); sample.SetBounds(414, 94, 160, 38); sample.Click += delegate { Try(LoadDefaultSong); }; p.Controls.Add(sample);
            Label pickerLabel = Label("乐曲选择", 10, true); pickerLabel.SetBounds(0, 146, 85, 29); p.Controls.Add(pickerLabel);
            songPicker.DropDownStyle = ComboBoxStyle.DropDownList; songPicker.SetBounds(92, 147, 365, 30); p.Controls.Add(songPicker);
            songPicker.SelectionChangeCommitted += delegate
            {
                int index = songPicker.SelectedIndex;
                if (index < 0) return;
                try { OpenSong(songs.Paths[index], false); }
                catch (Exception ex) { songPicker.SelectedIndex = activeSongIndex; ReportImportError(ex); }
            };
            songLabel.SetBounds(472, 144, 430, 33); songLabel.AutoEllipsis = true; songLabel.ForeColor = Muted; p.Controls.Add(songLabel);
            scoreText.TextChanged += delegate
            {
                if (loadingSong) return;
                activeSongIndex = -1; songPicker.SelectedIndex = -1; scoreEdited = true;
                songLabel.Text = "当前 · " + SongName; scoreInfo.Text = "内容已编辑，可点击「检查乐谱」。";
            };
            scoreText.Multiline = true; scoreText.AcceptsTab = true; scoreText.AcceptsReturn = true; scoreText.ScrollBars = ScrollBars.Both; scoreText.WordWrap = false;
            scoreText.Font = new Font("Consolas", 13); scoreText.BorderStyle = BorderStyle.FixedSingle; scoreText.SetBounds(0, 193, 908, 327); scoreText.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(scoreText);
            scoreInfo.SetBounds(0, 532, 908, 34); scoreInfo.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom; scoreInfo.ForeColor = Muted; p.Controls.Add(scoreInfo);
            Label help = Label("例：BPM=135\n3:1 1:0.5 5:1.5 6:0.5 4:0.5   或   D:1 A:0.5 J:1.5 K:0.5 F:0.5\n0:1 = 休止一拍；~:1 / ～:1 = 延长前音一拍；| = 小节分隔；# 后可写注释。", 10, false);
            help.SetBounds(0, 575, 908, 86); help.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Bottom; p.Controls.Add(help);
        }
        void BuildVision()
        {
            Panel p = Page("按钮识别", "定位图2中的 1—7 数字。自动识别不成功时，可在窗口截图上依次点击七个数字中心。");
            Button capture = Button("截图并自动识别", true); capture.SetBounds(0, 94, 174, 38); capture.Click += delegate { CaptureAndFind(true); }; p.Controls.Add(capture); locked.Add(capture);
            Button manualButton = Button("截图后手动校准", false); manualButton.SetBounds(186, 94, 174, 38); manualButton.Click += delegate { CaptureAndFind(false); }; p.Controls.Add(manualButton); locked.Add(manualButton);
            Button load = Button("用图片测试识别", false); load.SetBounds(372, 94, 174, 38); load.Click += LoadImage; p.Controls.Add(load); locked.Add(load);
            Button clear = Button("清除定位", false); clear.SetBounds(558, 94, 120, 38); clear.Click += delegate { calibration = null; calibrationTarget = null; picture.Invalidate(); recognitionInfo.Text = "定位已清除。"; }; p.Controls.Add(clear); locked.Add(clear);
            picture.BackColor = Rail; picture.BorderStyle = BorderStyle.FixedSingle; picture.SizeMode = PictureBoxSizeMode.Zoom; picture.SetBounds(0, 152, 908, 430); picture.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right; picture.Paint += PaintPoints; picture.MouseClick += PointClick; p.Controls.Add(picture);
            recognitionInfo.Text = "尚未定位。先在「运行」页选择游戏窗口，并打开乐器界面。"; recognitionInfo.SetBounds(0, 596, 908, 58); recognitionInfo.ForeColor = Muted; recognitionInfo.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right; p.Controls.Add(recognitionInfo);
        }
        void BuildSettings()
        {
            Panel p = Page("设置", "乐谱中的 A S D F J K L 表示固定的七个音；实际发送的按键可在这里修改。");
            Label keysTitle = Label("按键映射", 13, true); keysTitle.SetBounds(0, 100, 600, 34); p.Controls.Add(keysTitle);
            for (int i = 0; i < 7; i++)
            {
                Label l = Label((i + 1) + "", 12, true); l.TextAlign = ContentAlignment.MiddleCenter; l.SetBounds(i * 102, 152, 82, 30); p.Controls.Add(l);
                mappingFields[i] = new TextBox { MaxLength = 1, CharacterCasing = CharacterCasing.Upper, TextAlign = HorizontalAlignment.Center, Font = new Font("Consolas", 16), Text = ScoreParser.DefaultKeys[i].ToString() };
                mappingFields[i].TextChanged += delegate
                {
                    if (runActive || performance.Score == null) return;
                    try { performance.Mapping = ReadMapping(); RefreshViews(); }
                    catch (FormatException) { } // Wait for the user to finish the mapping.
                };
                mappingFields[i].SetBounds(i * 102, 190, 82, 38); p.Controls.Add(mappingFields[i]); locked.Add(mappingFields[i]);
            }
            Button reset = Button("恢复默认", false); reset.SetBounds(0, 250, 136, 38); reset.Click += delegate { for (int i = 0; i < 7; i++) mappingFields[i].Text = ScoreParser.DefaultKeys[i].ToString(); }; p.Controls.Add(reset); locked.Add(reset);
            BuildMiniSettings(p);
            Label shortcuts = Label("快捷键", 13, true); shortcuts.SetBounds(0, 447, 700, 34); p.Controls.Add(shortcuts);
            Label detail = Label("F6   开始播放（仅在空闲时生效）\nF7   暂停／继续（暂停会松开按键）\nF8   立即停止并释放已按下的键\n\n最小化到系统托盘；双击托盘图标返回。点击窗口 × 会停止并退出。\n设置在退出时保存，每次启动载入开头示例。软件不会自动开始演奏。", 10, false); detail.SetBounds(0, 482, 840, 149); p.Controls.Add(detail);
        }
        void Try(Action action) { try { action(); } catch (Exception e) { Log(e.Message); MessageBox.Show(this, e.Message, "七音演奏助手", MessageBoxButtons.OK, MessageBoxIcon.Information); } }
        AppSettings LoadSettings()
        {
            try { using (FileStream f = File.OpenRead(Path.Combine(dataPath, "settings.xml"))) return (AppSettings)new XmlSerializer(typeof(AppSettings)).Deserialize(f); }
            catch { return new AppSettings(); }
        }
        static void SetNumber(NumericUpDown n, decimal value) { n.Value = Math.Max(n.Minimum, Math.Min(n.Maximum, value)); }
        void ApplySettings()
        {
            SetNumber(bpm, settings.Bpm); SetNumber(defaultBeats, settings.DefaultBeats); SetNumber(countdown, settings.Countdown); SetNumber(tapMs, settings.TapMs); SetNumber(repeats, settings.Repeats);
            mode.SelectedIndex = Math.Max(0, Math.Min(2, settings.Mode)); sustain.Checked = settings.Sustain; guard.Checked = settings.Guard;
            if (settings.Mapping != null && settings.Mapping.Length == 7) for (int i = 0; i < 7; i++) mappingFields[i].Text = settings.Mapping[i].ToString();
            infinite.Checked = settings.Infinite;
            try { LoadDefaultSong(); }
            catch (Exception e) { scoreInfo.Text = "默认乐曲载入失败 · " + e.Message; scoreInfo.ForeColor = Accent; Log(scoreInfo.Text); }
        }
        int activeSongIndex = -1;
        string SongName { get { return scoreTitle + (scoreEdited ? "（已编辑）" : ""); } }
        void LoadDefaultSong()
        {
            string path = Path.Combine(songs.Folder, "Ripples_intro.txt");
            string text; Score parsed = songs.Read(path, (double)bpm.Value, (double)defaultBeats.Value, out text);
            ShowSong(text, parsed, "Ripples of Past Reverie · 开头示例", -1);
        }
        void OpenSong(string path, bool import)
        {
            string text; Score parsed = songs.Read(path, (double)bpm.Value, (double)defaultBeats.Value, out text);
            int index = import ? songs.Register(path) : songPicker.SelectedIndex;
            if (index == songPicker.Items.Count) songPicker.Items.Add(Path.GetFileName(path));
            ShowSong(text, parsed, Path.GetFileName(path), index);
            Log((import ? "导入乐谱 · " : "切换乐曲 · ") + scoreTitle);
        }
        void ShowSong(string text, Score score, string name, int index)
        {
            loadingSong = true;
            try
            {
                scoreText.Text = text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Environment.NewLine);
                scoreTitle = name; scoreEdited = false; activeSongIndex = index; songPicker.SelectedIndex = index;
                songLabel.Text = "当前 · " + name; ShowScoreInfo(score);
            }
            finally { loadingSong = false; }
        }
        void ShowTempo(Score score, bool test)
        {
            bool fixedTempo = score != null && (score.HasTempoMark || test);
            tempoLabel.Text = test ? "速度 BPM（三音测试）" : fixedTempo ? "速度 BPM（来自乐谱）" : "速度 BPM（手动）";
            if (fixedTempo) tempoDisplay.Text = score.Bpm.ToString("G", CultureInfo.CurrentCulture);
            bpm.Visible = !fixedTempo;
            tempoDisplay.Visible = fixedTempo;
        }
        void ShowScoreInfo(Score parsed)
        {
            if (!runActive)
            {
                ShowTempo(parsed, false);
                runText = scoreText.Text;
                string mapping;
                try { mapping = ReadMapping(); } catch (FormatException) { mapping = ScoreParser.DefaultKeys; }
                performance.Load(parsed, Path.GetFileNameWithoutExtension(scoreTitle).Replace('_', ' '), mapping);
                StatusText = "待启动";
            }
            scoreInfo.Text = "解析成功 · " + parsed.Notes.Count + " 段 · " + parsed.TotalBeats.ToString("0.###") + " 拍 · BPM " + parsed.Bpm.ToString("0.#") + " · 约 " + parsed.Seconds.ToString("0.#") + " 秒";
            scoreInfo.ForeColor = Muted;
        }
        void ReportImportError(Exception e)
        {
            Log("乐谱载入失败 · " + e.Message);
            MessageBox.Show(this, e.Message, "乐谱载入失败", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        string ReadMapping()
        {
            string result = "";
            foreach (TextBox field in mappingFields)
            {
                string s = field.Text.Trim().ToUpperInvariant();
                if (s.Length != 1 || !((s[0] >= 'A' && s[0] <= 'Z') || (s[0] >= '0' && s[0] <= '9'))) throw new FormatException("每个实际按键必须是一个英文字母或数字。");
                if (result.IndexOf(s[0]) >= 0) throw new FormatException("七个实际按键不能重复。");
                result += s;
            }
            return result;
        }
        Score ValidateScore(bool showError)
        {
            try
            {
                Score parsed = ScoreParser.Parse(scoreText.Text, (double)bpm.Value, (double)defaultBeats.Value);
                ShowScoreInfo(parsed); return parsed;
            }
            catch (Exception e) { if (!runActive) ShowTempo(null, false); scoreInfo.Text = e.Message; scoreInfo.ForeColor = Accent; if (showError) { Log("乐谱检查失败 · " + e.Message); MessageBox.Show(this, e.Message, "乐谱格式"); } return null; }
        }
        void ImportScore(object sender, EventArgs e)
        {
            using (OpenFileDialog d = new OpenFileDialog { Filter = "乐谱文本|*.txt;*.score|所有文件|*.*", InitialDirectory = songs.Folder, RestoreDirectory = true })
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    try { OpenSong(d.FileName, true); }
                    catch (Exception ex) { ReportImportError(ex); }
                }
        }
        void SaveScore(object sender, EventArgs e)
        {
            using (SaveFileDialog d = new SaveFileDialog { Filter = "乐谱文本|*.txt", FileName = "my_score.txt" })
                if (d.ShowDialog(this) == DialogResult.OK) Try(delegate { File.WriteAllText(d.FileName, scoreText.Text, new UTF8Encoding(true)); });
        }
        void RefreshTargets()
        {
            Target old = targets.SelectedItem as Target; targets.Items.Clear();
            try
            {
                List<Target> list = Native.ListTargets(); foreach (Target t in list) targets.Items.Add(t);
                int selected = -1;
                for (int i = 0; i < list.Count; i++)
                    if ((old != null && list[i].Handle == old.Handle) || (old == null && list[i].Title == settings.LastTarget)) { selected = i; break; }
                if (selected < 0)
                    for (int i = 0; i < list.Count; i++) if (list[i].Title.IndexOf("星布") >= 0 || list[i].Title.IndexOf("Petit", StringComparison.OrdinalIgnoreCase) >= 0) { selected = i; break; }
                // Require explicit selection for unrelated windows.
                targets.SelectedIndex = selected;
                if (list.Count == 0) Log("未找到目标窗口；请先打开游戏，再点击刷新。");
            }
            catch (Exception e) { Log("刷新窗口失败：" + e.Message); }
        }
        bool SameTarget(Target a, Target b) { return a != null && b != null && a.Handle == b.Handle && a.ProcessId == b.ProcessId; }
        void SetLocked(bool value)
        {
            foreach (Control c in locked) c.Enabled = !value;
            repeats.Enabled = !value && !infinite.Checked;
            startButton.Enabled = !value;
            if (value) { pauseButton.Enabled = true; stopButton.Enabled = true; }
        }
        void Start(bool test, OutputMode? testMode)
        {
            if (runActive || player.Running) return;
            OutputMode selectedMode = testMode.HasValue ? testMode.Value : (OutputMode)mode.SelectedIndex;
            if (test) BeginTest(selectedMode);
            try
            {
                string mapping = ReadMapping();
                Score parsed = test ? ScoreParser.Parse("1:1 2:1 3:2", 120, 1) : ValidateScore(true);
                if (parsed == null) return;
                bool isPreview = preview.Checked && !test;
                Target target = targets.SelectedItem as Target;

                if (test) Diagnostic(Native.FocusReport(target));
                if (!isPreview)
                {
                    Native.Validate(target);
                    if ((guard.Checked || selectedMode == OutputMode.BackgroundClicks) && (!SameTarget(target, calibrationTarget) || calibration == null || calibration.Length != 7 || Native.Validate(target) != calibrationSize))
                        throw new InvalidOperationException("请先到「按钮识别」页，对当前游戏窗口完成自动识别或手动校准。\n仅测试按键时，也可以暂时关闭「识别丢失时自动暂停」。");
                }
                Point[] verifiedPoints = calibration == null ? null : (Point[])calibration.Clone();
                Action initialCheck = null;
                if (!isPreview && guard.Checked)
                    initialCheck = delegate
                    {
                        using (Bitmap frame = Native.Capture(target))
                            if (recognizer == null || recognizer.Check(frame, verifiedPoints) < 0.77)
                                throw new InvalidOperationException("开始前未识别到七音演奏界面，请重新校准或检查窗口。");
                    };
                IOutput output = isPreview ? (IOutput)new PreviewOutput() : new WindowOutput(target, selectedMode, mapping, calibration, initialCheck, test ? (Action<string>)Diagnostic : null);
                testRun = test; runActive = true; activeMapping = mapping;
                ShowTempo(parsed, test);
                previewRun = isPreview; playTarget = target;
                playPoints = calibration == null ? null : (Point[])calibration.Clone();
                runId++; failures = 0; lastMonitor = DateTime.UtcNow.AddSeconds((double)countdown.Value);
                runText = scoreText.Text;
                if (test) performance.Load(parsed, "三音测试", mapping);
                StatusText = test ? "准备三音测试" : "准备播放";
                if (settings.MiniAuto && !test && !mini.Visible) ToggleMini();
                SetLocked(true); pauseButton.Text = "暂停  F7";
                string loop = infinite.Checked ? "无限循环" : "共 " + (int)repeats.Value + " 遍";
                if (!test) Log("开始播放 · " + SongName + " · " + ModeNames[(int)selectedMode] + " · BPM " + parsed.Bpm + " · " + loop + (isPreview ? " · 仅预览" : ""));
                player.Start(parsed, output, (double)countdown.Value, sustain.Checked, (int)tapMs.Value, test ? 1 : (int)repeats.Value, !test && infinite.Checked);
                displayTimer.Start();
            }
            catch (Exception e)
            {
                runActive = false; SetLocked(false);
                if (test) { Diagnostic("测试未启动 · " + e.Message); testStatus.Text = "测试未启动 · 请查看下方详情"; }
                else { Log("启动失败 · " + e.Message); MessageBox.Show(this, e.Message, "七音演奏助手"); }
            }
        }
        void TogglePause()
        {
            if (!player.Running) return;
            if (player.Paused) { failures = 0; lastMonitor = DateTime.UtcNow; player.Resume(); StatusText = player.RoundSeconds > 0 ? PlaybackState() : "准备播放"; pauseButton.Text = "暂停  F7"; }
            else { player.Pause("用户暂停"); pauseButton.Text = "继续  F7"; StatusText = "已暂停"; }
        }
        void Stop() { if (player.Running) { player.Stop(); StatusText = "正在停止…"; } }
        void RegisterKeys()
        {
            if (!Native.IsWindows) return;
            List<string> failed = new List<string>();
            for (int i = 0; i < 3; i++) if (!Native.RegisterHotKey(Handle, 710 + i, 0x4000, (uint)(0x75 + i))) failed.Add("F" + (6 + i));
            if (failed.Count > 0) { hotkeyInfo.Text = "快捷键被占用：" + string.Join("、", failed.ToArray()) + "，请使用界面按钮。"; Log(hotkeyInfo.Text); }
        }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312)
            {
                if (m.WParam.ToInt32() == 710) Start(false, null);
                if (m.WParam.ToInt32() == 711) TogglePause();
                if (m.WParam.ToInt32() == 712) Stop();
            }
            base.WndProc(ref m);
        }
        void Restore() { Show(); WindowState = FormWindowState.Normal; Activate(); }
        void Tick(object sender, EventArgs args)
        {
            UpdateJournal();
            if (!player.Running || previewRun || !guard.Checked || player.Paused) return;
            if (monitorBusy != 0)
            {
                if ((DateTime.UtcNow - monitorStarted).TotalSeconds > 4)
                {
                    player.Pause("窗口截图超时，请恢复游戏并检查截图"); pauseButton.Text = "继续  F7"; StatusText = "截图超时 · 已暂停";
                }
                return;
            }
            if ((DateTime.UtcNow - lastMonitor).TotalMilliseconds < 900) return;
            if (Interlocked.CompareExchange(ref monitorBusy, 1, 0) != 0) return;
            monitorStarted = DateTime.UtcNow; lastMonitor = monitorStarted;
            Target target = playTarget; Point[] points = playPoints; long generation = runId;
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool ok = false; string error = "未识别到七音按钮";
                try
                {
                    using (Bitmap bitmap = Native.Capture(target))
                    {
                        double confidence = recognizer == null ? 0 : recognizer.Check(bitmap, points);
                        ok = confidence >= 0.77;
                        error = "按钮识别置信度 " + confidence.ToString("P0");
                    }
                }
                catch (Exception e) { error = e.Message; }
                finally { Interlocked.Exchange(ref monitorBusy, 0); }
                UI(delegate
                {
                    if (generation != runId || !player.Running) return;
                    if (ok) failures = 0;
                    else if (++failures >= 2)
                    {
                        player.Pause(error); pauseButton.Text = "继续  F7"; StatusText = "识别丢失 · 已暂停";
                    }
                });
            });
        }
        RectangleF ImageRect()
        {
            if (shot == null) return RectangleF.Empty;
            float factor = Math.Min(picture.ClientSize.Width / (float)shot.Width, picture.ClientSize.Height / (float)shot.Height);
            return new RectangleF((picture.ClientSize.Width - shot.Width * factor) / 2, (picture.ClientSize.Height - shot.Height * factor) / 2, shot.Width * factor, shot.Height * factor);
        }
        void PaintPoints(object sender, PaintEventArgs e)
        {
            if (shot == null || calibration == null) return;
            RectangleF area = ImageRect(); float scale = area.Width / shot.Width;
            for (int i = 0; i < calibration.Length; i++)
            {
                float x = area.X + calibration[i].X * scale, y = area.Y + calibration[i].Y * scale;
                using (Pen pen = new Pen(Accent, 2)) e.Graphics.DrawEllipse(pen, x - 13, y - 13, 26, 26);
                using (Brush b = new SolidBrush(Accent)) e.Graphics.DrawString((i + 1).ToString(), Font, b, x + 15, y - 13);
            }
        }
        void ShowShot(Bitmap bitmap, Target target)
        {
            Bitmap old = shot; shot = bitmap; picture.Image = shot; if (old != null) old.Dispose();
            shotTarget = target; calibration = null; calibrationTarget = null; calibrationSize = bitmap.Size; picture.Invalidate();
        }
        void CaptureAndFind(bool automatic)
        {
            if (player.Running) return;
            Target target = targets.SelectedItem as Target;
            if (target == null) { MessageBox.Show(this, "请先在运行页选择目标窗口。"); return; }
            recognitionInfo.Text = "正在获取窗口截图…";
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    Bitmap bitmap = Native.Capture(target);
                    UI(delegate
                    {
                        if (player.Running || !SameTarget(target, targets.SelectedItem as Target)) { bitmap.Dispose(); return; }
                        ShowShot(bitmap, target);
                        if (automatic) FindOnShot();
                        else { manual = true; recognitionInfo.Text = "请依次点击数字 1、2、3、4、5、6、7 的中心（不是底部的按键字母）。"; }
                    });
                }
                catch (Exception e) { UI(delegate { recognitionInfo.Text = e.Message; Log(e.Message); }); }
            });
        }
        void FindOnShot()
        {
            if (recognizer == null) { recognitionInfo.Text = "参考模板不可用，请使用手动校准。"; manual = true; return; }
            manual = false; recognitionInfo.Text = "正在匹配七个数字…";
            Bitmap snapshot = (Bitmap)shot.Clone(); Target sourceTarget = shotTarget; Bitmap original = shot;
            ThreadPool.QueueUserWorkItem(delegate
            {
                Recognition found = null; string error = null;
                try { using (snapshot) found = recognizer.Find(snapshot); } catch (Exception e) { error = e.Message; }
                UI(delegate
                {
                    if (shot != original || player.Running) return;
                    if (found == null)
                    {
                        recognitionInfo.Text = error ?? "自动识别未通过。可直接在此截图上依次点击七个数字中心完成校准。";
                        calibration = null; manual = true; Log(recognitionInfo.Text);
                    }
                    else
                    {
                        calibration = found.Points; calibrationTarget = sourceTarget; calibrationSize = shot.Size;
                        recognitionInfo.Text = "已定位 7 个按钮 · 置信度 " + found.Confidence.ToString("P0") + (sourceTarget == null ? " · 图片测试结果，不能作为实际窗口定位。" : " · 可到测试页进行三音测试。");
                        picture.Invalidate(); Log(recognitionInfo.Text);
                    }
                });
            });
        }
        void LoadImage(object sender, EventArgs args)
        {
            using (OpenFileDialog d = new OpenFileDialog { Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp", InitialDirectory = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets") })
                if (d.ShowDialog(this) == DialogResult.OK) Try(delegate { using (Bitmap original = new Bitmap(d.FileName)) ShowShot(new Bitmap(original), null); FindOnShot(); });
        }
        void PointClick(object sender, MouseEventArgs e)
        {
            if (!manual || shot == null || player.Running) return;
            RectangleF area = ImageRect(); if (!area.Contains(e.Location)) return;
            Point point = new Point((int)((e.X - area.X) * shot.Width / area.Width), (int)((e.Y - area.Y) * shot.Height / area.Height));
            List<Point> points = calibration == null ? new List<Point>() : new List<Point>(calibration);
            if (points.Count > 0 && point.X <= points[points.Count - 1].X) { recognitionInfo.Text = "请按从左到右的顺序选择；可点击「清除定位」重新开始。"; return; }
            points.Add(point); calibration = points.ToArray(); picture.Invalidate();
            if (points.Count == 7)
            {
                manual = false; calibrationTarget = shotTarget; calibrationSize = shot.Size;
                recognitionInfo.Text = shotTarget == null ? "图片上的七个位置已记录，仅供测试。" : "手动校准完成。可到测试页试奏；如数字外观不同，可关闭识别丢失自动暂停。";
                Log(recognitionInfo.Text);
            }
            else recognitionInfo.Text = "已记录 " + points.Count + " 个位置，请点击数字 " + (points.Count + 1) + " 的中心。";
        }
        void OnClosing(object sender, FormClosingEventArgs e)
        {
            closing = true;
            displayTimer.Dispose();
            SaveMiniPosition();
            mini.Dispose();
            timer.Stop(); player.Stop(); player.Join(1500);
            Log("软件退出。"); FlushJournal();
            if (Native.IsWindows) for (int i = 0; i < 3; i++) Native.UnregisterHotKey(Handle, 710 + i);
            tray.Visible = false; tray.Dispose();
            if (shot != null) { picture.Image = null; shot.Dispose(); }
            if (designOnly) return;
            try
            {
                settings.Bpm = bpm.Value; settings.DefaultBeats = defaultBeats.Value; settings.Countdown = countdown.Value; settings.TapMs = tapMs.Value; settings.Repeats = repeats.Value; settings.Mode = mode.SelectedIndex; settings.Sustain = sustain.Checked; settings.Guard = guard.Checked; settings.Infinite = infinite.Checked; settings.Record = writeLog; settings.KeyDetails = writeDetails; settings.AutoSave = autoWrite;
                try { settings.Mapping = ReadMapping(); } catch { settings.Mapping = ScoreParser.DefaultKeys; }
                Target t = targets.SelectedItem as Target; settings.LastTarget = t == null ? "" : t.Title;
                Directory.CreateDirectory(dataPath);
                using (FileStream f = File.Create(Path.Combine(dataPath, "settings.xml"))) new XmlSerializer(typeof(AppSettings)).Serialize(f, settings);
            }
            catch { }
        }
        void LoadDesignPreview()
        {
            targets.Items.Add(new Target { Handle = IntPtr.Zero, ProcessId = 0, Title = "星布谷地 · 界面预览（不会发送按键）" }); targets.SelectedIndex = targets.Items.Count - 1;

        }
        public void PrepareRenderPage(string name)
        {
            if (!pages.ContainsKey(name)) return;
            Navigate(name);
            if (name == "按钮识别")
            {
                using (Bitmap reference = new Bitmap(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "assets", "keyboard.png")))
                    ShowShot(new Bitmap(reference), null);
                FindOnShot();
            }
        }
    }
}
