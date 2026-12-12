using System;
using System.Drawing;
using System.Windows.Forms;

namespace SevenNote
{
    public sealed partial class MainForm
    {
        // Both views display the same immutable score snapshot throughout a run.
        sealed class Performance
        {
            public Score Score;
            public string Title, Subtitle, Credit, State = "待启动", Mapping = ScoreParser.DefaultKeys;
            public int Row, Key = -1;
            public double Elapsed, Length;

            public void Load(Score score, string fallback, string mapping)
            {
                Score = score;
                Mapping = mapping;
                Title = score.Chinese.Length > 0 ? score.Chinese :
                    score.English.Length > 0 ? score.English : fallback;
                Subtitle = score.Chinese.Length > 0 ? score.English : "";
                Credit = score.Artist;
                if (score.Instrument.Length > 0)
                    Credit += (Credit.Length > 0 ? "   ·   " : "") + score.Instrument;
                Length = score.Seconds;
                Seek(0);
                Key = -1;
            }
            public void Seek(double seconds)
            {
                Elapsed = Math.Min(Length, seconds);
                Row = Score.RowAt(Elapsed * Score.Bpm / 60);
            }
        }

        sealed class MusicView : Control
        {
            readonly Performance data;
            readonly bool floating;
            static readonly string Family = Native.IsWindows ? "Microsoft YaHei UI" : "Noto Sans CJK SC";
            readonly Font heading = new Font(Family, 20, FontStyle.Bold, GraphicsUnit.Pixel);
            readonly Font normal = new Font(Family, 14, FontStyle.Regular, GraphicsUnit.Pixel);
            readonly Font small = new Font(Family, 13, FontStyle.Regular, GraphicsUnit.Pixel);
            readonly Font key = new Font(Family, 15, FontStyle.Bold, GraphicsUnit.Pixel);
            readonly Font[] plain = new Font[6], bold = new Font[6];
            const TextFormatFlags Single = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;
            const TextFormatFlags Wrap = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            int fittedRow = -1, fittedWidth, fittedHeight, fittedSize;
            Score fittedScore;
            readonly int[] rowHeights = new int[4], textHeights = new int[4];

            public MusicView(Performance model, bool mini)
            {
                data = model;
                floating = mini;
                DoubleBuffered = true;
                ResizeRedraw = true;
                BackColor = Color.White;
                TabStop = false;
                SetStyle(ControlStyles.Selectable, false);
                for (int i = 0; i < plain.Length; i++)
                {
                    string family = Native.IsWindows ? "Consolas" : "DejaVu Sans Mono";
                    plain[i] = new Font(family, 16 - i, FontStyle.Regular, GraphicsUnit.Pixel);
                    bold[i] = new Font(family, 16 - i, FontStyle.Bold, GraphicsUnit.Pixel);
                }
            }
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    heading.Dispose(); normal.Dispose(); small.Dispose(); key.Dispose();
                    foreach (Font f in plain) f.Dispose();
                    foreach (Font f in bold) f.Dispose();
                }
                base.Dispose(disposing);
            }
            static void Write(Graphics g, string text, Font font, Color color, int x, int y, int w, int h,
                              TextFormatFlags alignment = TextFormatFlags.Left)
            {
                if (w > 0 && h > 0)
                    TextRenderer.DrawText(g, text, font, new Rectangle(x, y, w, h), color, Single | alignment);
            }
            static void Fill(Graphics g, Color color, int x, int y, int w, int h)
            {
                using (Brush brush = new SolidBrush(color)) g.FillRectangle(brush, x, y, w, h);
            }
            static string TimeText(double seconds)
            {
                int t = (int)seconds;
                return (t / 60).ToString("00") + ":" + (t % 60).ToString("00");
            }
            // Allow long runs to wrap within their original measure. Fit all four together.
            void MeasureRows(Graphics g, int width, int height)
            {
                if (data.Row == fittedRow && data.Score == fittedScore && fittedWidth == width && fittedHeight == height) return;
                fittedRow = data.Row; fittedScore = data.Score; fittedWidth = width; fittedHeight = height;
                for (int size = 0; size < plain.Length; size++)
                {
                    int total = 0;
                    for (int i = 0; i < 4; i++)
                    {
                        int index = data.Row + i;
                        string text = index < data.Score.Rows.Count ? data.Score.Rows[index].Text : " ";
                        Font f = i == 0 ? bold[size] : plain[size];
                        int pixels = TextRenderer.MeasureText(g, text, f, new Size(width, 10000), Wrap).Height;
                        textHeights[i] = pixels;
                        rowHeights[i] = Math.Max(f.Height, pixels) + 2;
                        total += rowHeights[i];
                    }
                    fittedSize = size;
                    if (total <= height)
                    {
                        for (int i = 0; i < 4; i++) rowHeights[i] += (height - total) / 4;
                        return;
                    }
                }
                for (int i = 0; i < 4; i++) rowHeights[i] = height / 4;
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                int w = Width;
                if (data.Score == null || w < 160) return;
                int right = floating ? 44 : 15;
                Fill(g, Pink, 0, 0, w, 87);
                Write(g, data.Title, heading, Ink, 15, 4, w - 172 - right, 32);
                Write(g, data.State, small, Accent, w - right - 155, 7, 155, 26, TextFormatFlags.Right);
                Write(g, data.Subtitle, normal, Ink, 16, 35, w - 32, 23);
                Write(g, data.Credit, small, Muted, 16, 58, w - 32, 23);
                if (floating) Write(g, "×", heading, Muted, w - 34, 2, 32, 32, TextFormatFlags.HorizontalCenter);

                int footer = Height - 95;
                int y = 94;
                MeasureRows(g, w - 28, footer - y - 4);
                for (int i = 0; i < 4 && data.Row + i < data.Score.Rows.Count; i++)
                {
                    string text = data.Score.Rows[data.Row + i].Text;
                    Font f = i == 0 ? bold[fittedSize] : plain[fittedSize];
                    int available = rowHeights[i];
                    int h = textHeights[i];
                    int pad = Math.Max(0, (available - h) / 2);
                    TextRenderer.DrawText(g, text, f, new Rectangle(14, y + pad, w - 28, available - pad),
                        i == 0 ? Accent : Color.FromArgb(73, 75, 90), Wrap | TextFormatFlags.EndEllipsis);
                    y += available;
                }

                double ratio = data.Length > 0 ? data.Elapsed / data.Length : 0;
                Write(g, TimeText(data.Elapsed) + "  /  " + TimeText(data.Length), small, Muted, 12, footer, w / 2, 21);
                Write(g, (100 * ratio).ToString("0.0") + "%", small, Muted, w - 98, footer, 86, 21, TextFormatFlags.Right);
                Fill(g, Line, 12, footer + 25, w - 24, 5);
                Fill(g, Accent, 12, footer + 25, (int)Math.Round((w - 24) * ratio), 5);
                for (int i = 0; i < 7; i++)
                {
                    int x = 12 + i * (w - 18) / 7;
                    int tile = 12 + (i + 1) * (w - 18) / 7 - x - 6;
                    bool held = i == data.Key;
                    Fill(g, held ? Accent : Rail, x, footer + 39, tile, 52);
                    Write(g, (i + 1).ToString(), small, held ? Color.White : Muted, x, footer + 42, tile, 21, TextFormatFlags.HorizontalCenter);
                    Write(g, data.Mapping[i].ToString(), key, held ? Color.White : Ink, x, footer + 62, tile, 24, TextFormatFlags.HorizontalCenter);
                }
            }
        }

        sealed class MiniPlayer : Form
        {
            public readonly MusicView View;
            public bool ClickThrough;
            Point dragOffset;
            bool dragging;
            public MiniPlayer(Performance model, Action hide)
            {
                Text = "七音演奏助手 · 悬浮乐谱";
                AutoScaleMode = AutoScaleMode.None;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                BackColor = Line;
                Padding = new Padding(1);
                ClientSize = new Size(524, 346);
                View = new MusicView(model, true) { Dock = DockStyle.Fill };
                Controls.Add(View);
                View.MouseDown += delegate(object sender, MouseEventArgs e)
                {
                    if (e.Button != MouseButtons.Left || ClickThrough) return;
                    if (e.X >= View.Width - 36 && e.Y < 36) { hide(); return; }
                    dragOffset = PointToClient(Cursor.Position);
                    dragging = true;
                    View.Capture = true;
                };
                View.MouseMove += delegate
                {
                    if (dragging && View.Capture)
                        Location = new Point(Cursor.Position.X - dragOffset.X, Cursor.Position.Y - dragOffset.Y);
                };
                View.MouseUp += delegate { dragging = false; View.Capture = false; };
                View.MouseCaptureChanged += delegate { dragging = false; };
                FormClosing += delegate(object sender, FormClosingEventArgs e)
                {
                    if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; hide(); }
                };
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    if (Native.IsWindows)
                    {
                        cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                        if (ClickThrough) cp.ExStyle |= 0x80000 | 0x20; // layered + transparent
                    }
                    return cp;
                }
            }
            public void Apply(bool pin, bool pass, int percent)
            {
                TopMost = pin;
                // Keep the window layered even at the highest pass-through opacity.
                Opacity = pass && percent == 100 ? 0.999 : percent / 100.0;
                if (ClickThrough != pass)
                {
                    ClickThrough = pass;
                    if (IsHandleCreated && Native.IsWindows) RecreateHandle();
                }
            }
        }
    }
}
