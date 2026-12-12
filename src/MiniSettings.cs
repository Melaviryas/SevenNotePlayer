using System;
using System.Drawing;
using System.Windows.Forms;

namespace SevenNote
{
    public sealed partial class MainForm
    {
        string runText;
        string PlaybackState()
        {
            return previewRun ? "预览中 · 不发送按键" : testRun ? "三音测试中" : "正在演奏";
        }
        void RefreshViews()
        {
            if (closing) return;
            if (dashboard != null && dashboard.Visible) dashboard.Invalidate();
            if (mini.Visible) mini.View.Invalidate();
        }
        void SaveMiniPosition()
        {
            if (!settings.MiniRemember || !mini.Visible) return;
            settings.MiniX = mini.Left;
            settings.MiniY = mini.Top;
            settings.HasPosition = true;
        }
        void HideMini()
        {
            SaveMiniPosition();
            mini.Hide();
            showMini.Text = "显示悬浮窗";
        }
        void ToggleMini()
        {
            if (mini.Visible) { HideMini(); return; }
            Rectangle area = Screen.FromControl(this).WorkingArea;
            Point at = new Point(area.Right - mini.Width - 20, area.Top + 24);
            if (settings.MiniRemember && settings.HasPosition)
            {
                Point saved = new Point(settings.MiniX, settings.MiniY);
                Rectangle screen = Screen.FromPoint(saved).WorkingArea;
                if (screen.Contains(saved))
                    at = new Point(Math.Min(saved.X, screen.Right - mini.Width),
                                   Math.Min(saved.Y, screen.Bottom - mini.Height));
            }
            mini.Location = at;
            ApplyMiniOptions();
            mini.Show();
            showMini.Text = "隐藏悬浮窗";
        }
        void ApplyMiniOptions()
        {
            mini.Apply(settings.MiniPinned, settings.MiniPass, settings.MiniOpacity);
        }
        void BuildMiniSettings(Panel p)
        {
            Label title = Label("悬浮乐谱", 13, true);
            title.SetBounds(0, 306, 190, 34);
            p.Controls.Add(title);
            CheckBox auto = new CheckBox { Text = "播放时自动显示", Checked = settings.MiniAuto };
            CheckBox pin = new CheckBox { Text = "始终置顶", Checked = settings.MiniPinned };
            CheckBox remember = new CheckBox { Text = "记住位置", Checked = settings.MiniRemember };
            CheckBox pass = new CheckBox { Text = "鼠标穿透", Checked = settings.MiniPass };
            CheckBox[] boxes = { auto, pin, remember, pass };
            for (int i = 0; i < boxes.Length; i++)
            {
                boxes[i].SetBounds(i * 157, 345, 153, 32);
                p.Controls.Add(boxes[i]);
            }
            Label opacity = Label("不透明度 %", 10, false);
            opacity.SetBounds(0, 386, 100, 31);
            p.Controls.Add(opacity);
            NumericUpDown percent = new NumericUpDown();
            settings.MiniOpacity = Math.Max(20, Math.Min(100, settings.MiniOpacity));
            Numeric(percent, 20, 100, settings.MiniOpacity, 0);
            percent.SetBounds(108, 389, 74, 28);
            p.Controls.Add(percent);
            Label tip = Label("拖动窗口可移动位置。开启鼠标穿透后，可从运行页或托盘隐藏窗口。", 9, false);
            tip.ForeColor = Muted;
            tip.SetBounds(201, 386, 612, 32);
            p.Controls.Add(tip);
            auto.CheckedChanged += delegate { settings.MiniAuto = auto.Checked; };
            remember.CheckedChanged += delegate
            {
                settings.MiniRemember = remember.Checked;
                if (!remember.Checked) settings.HasPosition = false;
            };
            pin.CheckedChanged += delegate { settings.MiniPinned = pin.Checked; ApplyMiniOptions(); };
            pass.CheckedChanged += delegate { settings.MiniPass = pass.Checked; ApplyMiniOptions(); };
            percent.ValueChanged += delegate { settings.MiniOpacity = (int)percent.Value; ApplyMiniOptions(); };
        }
    }
}
