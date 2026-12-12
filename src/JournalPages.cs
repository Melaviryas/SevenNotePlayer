using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace SevenNote
{
    public sealed partial class MainForm
    {
        static readonly string[] ModeNames = { "前台按键", "后台按键", "后台点击" };
        readonly LogBuffer general = new LogBuffer(), diagnostics = new LogBuffer();
        readonly ComboBox logPeriod = new ComboBox(), testPeriod = new ComboBox();
        readonly TextBox testText = new TextBox();
        readonly Label archiveStatus = new Label(), testStatus = new Label();
        readonly CheckBox recordBox = new CheckBox(), detailsBox = new CheckBox(), autoBox = new CheckBox();
        readonly Button heard = Button("听到三个音", false), silent = Button("没有听到", false);
        SessionFiles archive;
        string currentPage = "", testName;
        int displayed = -1, testNumber;
        DateTime nextFlush;
        volatile bool writeLog, writeDetails, autoWrite;

        void InitializeLogs(bool designPreview)
        {
            writeLog = recordBox.Checked = settings.Record;
            writeDetails = detailsBox.Checked = settings.KeyDetails;
            autoWrite = autoBox.Checked = settings.AutoSave;
            detailsBox.Enabled = writeLog;
            if (designPreview) return;
            try { archive = new SessionFiles(Path.Combine(dataPath, "logs")); }
            catch (Exception e) { archiveStatus.Text = "自动日志目录不可用 · " + e.Message; }
        }
        void Log(string message) { if (writeLog) general.Add(message, autoWrite && archive != null); }
        void Diagnostic(string message) { diagnostics.Add(message, autoWrite && archive != null); }
        void FlushJournal()
        {
            if (archive == null) return;
            try { general.Flush(archive, false); diagnostics.Flush(archive, true); }
            catch (Exception e) { archiveStatus.Text = "自动保存失败 · " + e.Message; }
        }
        void UpdateJournal()
        {
            if (DateTime.UtcNow >= nextFlush)
            {
                nextFlush = DateTime.UtcNow.AddSeconds(1); FlushJournal();
            }
            RefreshLogView(false);
        }
        void RefreshLogView(bool reload)
        {
            bool test = currentPage == "测试";
            if (!test && currentPage != "日志") { displayed = -1; return; }
            bool previous = (test ? testPeriod : logPeriod).SelectedIndex == 1;
            LogBuffer buffer = test ? diagnostics : general;
            int revision = previous ? -2 : buffer.Version;
            if (!reload && revision == displayed) return;
            displayed = revision;
            TextBox box = test ? testText : logText;
            try
            {
                string value = previous ? (archive == null ? "" : archive.Previous(test, true)) : buffer.Snapshot(true);
                box.Text = value.Length == 0 && previous ? "上一次运行没有已保存的记录。" : value;
                box.SelectionStart = box.TextLength; box.ScrollToCaret();
            }
            catch (Exception e) { box.Text = "读取失败 · " + e.Message; }
        }
        void BuildReader(Panel page, bool test, int y)
        {
            ComboBox period = test ? testPeriod : logPeriod;
            period.DropDownStyle = ComboBoxStyle.DropDownList;
            period.Items.AddRange(new object[] { "本次运行", "上一次运行" }); period.SelectedIndex = 0;
            period.SetBounds(0, y + 4, 144, 30); page.Controls.Add(period);
            period.SelectedIndexChanged += delegate { RefreshLogView(true); };
            Button export = Button(test ? "保存测试记录" : "手动保存日志", false);
            export.SetBounds(158, y, 144, 38); page.Controls.Add(export);
            export.Click += delegate { Try(delegate { ExportLog(test); }); };
            if (!test)
            {
                Button clear = Button("清空本次日志", false); clear.SetBounds(316, y, 144, 38); page.Controls.Add(clear);
                period.SelectedIndexChanged += delegate { clear.Enabled = period.SelectedIndex == 0; };
                clear.Click += delegate
                {
                    if (MessageBox.Show(this, "清空本次运行日志及其自动保存副本？", "清空本次日志", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                    Try(delegate { if (archive != null) archive.Clear(false); general.Clear(); RefreshLogView(true); });
                };
            }
            TextBox box = test ? testText : logText;
            box.Multiline = true; box.ReadOnly = true; box.ScrollBars = ScrollBars.Vertical; box.BackColor = Color.White; box.Font = new Font(Font.FontFamily, 10);
            box.SetBounds(0, y + 54, 908, 644 - y - 54);
            box.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top | AnchorStyles.Bottom; page.Controls.Add(box);
        }
        void ExportLog(bool test)
        {
            bool previous = (test ? testPeriod : logPeriod).SelectedIndex == 1;
            string content = previous ? (archive == null ? "" : archive.Previous(test, false)) : (test ? diagnostics : general).Snapshot(false);
            if (content.Length == 0) { MessageBox.Show(this, "当前选择的记录为空。"); return; }
            using (SaveFileDialog dialog = new SaveFileDialog { Filter = "文本文件|*.txt", DefaultExt = "txt", AddExtension = true, RestoreDirectory = true, OverwritePrompt = true, FileName = SessionFiles.ExportName(test, DateTime.Now) })
                if (dialog.ShowDialog(this) == DialogResult.OK)
                {
                    if (archive != null && archive.IsReserved(dialog.FileName)) throw new IOException("此名称由自动日志使用，请选择其他文件名。");
                    File.WriteAllText(dialog.FileName, content, new UTF8Encoding(true));
                }
        }
        void BuildLog()
        {
            Panel page = Page("日志", "自动保存按软件启动次数保留两次。手动保存可选择位置，默认文件名带有保存时间。");
            CheckBox[] boxes = { recordBox, detailsBox, autoBox };
            string[] captions = { "记录运行日志", "记录逐键明细", "自动保存日志" };
            for (int i = 0; i < boxes.Length; i++)
            {
                boxes[i].Text = captions[i]; boxes[i].SetBounds(i * 176, 91, 162, 35); page.Controls.Add(boxes[i]);
            }
            recordBox.CheckedChanged += delegate { writeLog = recordBox.Checked; detailsBox.Enabled = writeLog; };
            detailsBox.CheckedChanged += delegate { writeDetails = detailsBox.Checked; };
            autoBox.CheckedChanged += delegate { autoWrite = autoBox.Checked; if (!autoWrite) FlushJournal(); };
            archiveStatus.Text = "关闭逐键明细后，仍记录曲名、播放、暂停、停止和错误。";
            archiveStatus.ForeColor = Muted; archiveStatus.SetBounds(0, 134, 895, 35); page.Controls.Add(archiveStatus);
            BuildReader(page, false, 188);
        }
        void BuildTest()
        {
            Panel page = Page("测试", "在运行页选好窗口后，选择一种方式试奏 1、2、3。前台测试请在倒计时内切回游戏。");
            for (int i = 0; i < ModeNames.Length; i++)
            {
                OutputMode kind = (OutputMode)i; Button b = Button(ModeNames[i], i == 0);
                b.SetBounds(i * 156, 94, 144, 40); b.Click += delegate { Start(true, kind); }; page.Controls.Add(b); locked.Add(b);
            }
            testStatus.Text = "等待三音测试"; testStatus.ForeColor = Accent; testStatus.SetBounds(0, 149, 360, 39); page.Controls.Add(testStatus);
            heard.SetBounds(365, 149, 134, 36); silent.SetBounds(509, 149, 125, 36);
            heard.Enabled = false; silent.Enabled = false; page.Controls.Add(heard); page.Controls.Add(silent);
            heard.Click += delegate { RecordHearing(true); }; silent.Click += delegate { RecordHearing(false); };
            Label detail = Label("查看投递目标、键盘焦点和系统返回值。游戏是否发声可在试奏后标记。", 9, false);
            detail.ForeColor = Muted; detail.SetBounds(0, 193, 880, 36); page.Controls.Add(detail);
            BuildReader(page, true, 245);
        }
        void BeginTest(OutputMode kind)
        {
            testPeriod.SelectedIndex = 0; heard.Enabled = false; silent.Enabled = false;
            testName = "测试 " + (++testNumber) + " · " + ModeNames[(int)kind];
            testStatus.Text = testName + " · 准备试奏";
            Diagnostic(testName + " · 三音 1 → 2 → 3 · 倒计时 " + countdown.Value + " 秒");
        }
        void FinishTest()
        {
            testStatus.Text = testName + (player.CompletedScore ? " · 试奏结束" : " · 试奏中断");
            heard.Enabled = true; silent.Enabled = true;
        }
        void RecordHearing(bool audible)
        {
            string result = audible ? "听到三个音" : "没有听到";
            testPeriod.SelectedIndex = 0; Diagnostic(testName + " · 用户确认：" + result);
            testStatus.Text = testName + " · " + result; heard.Enabled = false; silent.Enabled = false;
        }
    }
}
