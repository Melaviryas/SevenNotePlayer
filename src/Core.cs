using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;

namespace SevenNote
{
    public sealed class Note
    {
        public char Key;
        public double Beats;
        public int Line;
        public bool Rest { get { return Key == '0'; } }
        public Note(char key, double beats, int line) { Key = key; Beats = beats; Line = line; }
    }
    public sealed class ScoreRow
    {
        public readonly string Text;
        public readonly double Beat;
        public ScoreRow(string text, double beat) { Text = text; Beat = beat; }
    }
    public sealed class Score
    {
        public readonly List<Note> Notes = new List<Note>();
        public readonly List<ScoreRow> Rows = new List<ScoreRow>();
        public string Chinese = "", English = "", Artist = "", Instrument = "";
        public int RowAt(double beat)
        {
            int low = 0, high = Rows.Count;
            while (low + 1 < high)
            {
                int middle = (low + high) / 2;
                if (Rows[middle].Beat <= beat + 1e-9) low = middle;
                else high = middle;
            }
            return low;
        }
        public double Bpm;
        public bool HasTempoMark;
        public double TotalBeats { get { double b = 0; foreach (Note n in Notes) b += n.Beats; return b; } }
        public double Seconds { get { return TotalBeats * 60.0 / Bpm; } }
    }
    public static class ScoreParser
    {
        public const string DefaultKeys = "ASDFJKL";
        static double Duration(string text)
        {
            string[] pieces = text.Split(new char[] { '/' });
            double n;
            if (!double.TryParse(pieces[0], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n))
                throw new FormatException("拍数格式无效：" + text);
            if (pieces.Length == 2)
            {
                double d;
                if (!double.TryParse(pieces[1], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d) || d <= 0)
                    throw new FormatException("拍数的分母必须大于 0。");
                n /= d;
            }
            if (n < 0.03125 || n > 256 || double.IsNaN(n) || double.IsInfinity(n))
                throw new FormatException("每段拍数应在 1/32 到 256 之间。");
            return n;
        }
        public static Score Parse(string text, double bpm, double defaultBeats)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new FormatException("请先输入乐谱。");
            if (defaultBeats < 0.03125 || defaultBeats > 16) throw new FormatException("默认拍数无效。");
            Score result = new Score(); result.Bpm = bpm;
            string[] lines = text.Replace("\r", "").Split(new char[] { '\n' });
            double beat = 0;
            for (int l = 0; l < lines.Length; l++)
            {
                Match tag = Regex.Match(lines[l], @"^\s*#\s*(中文名|英文名|作者|乐器)\s*[:：]\s*(.+)$");
                if (tag.Success)
                {
                    string value = tag.Groups[2].Value.Trim();
                    switch (tag.Groups[1].Value)
                    {
                        case "中文名": result.Chinese = value; break;
                        case "英文名": result.English = value; break;
                        case "作者": result.Artist = value; break;
                        case "乐器": result.Instrument = value; break;
                    }
                    continue;
                }
                string line = Regex.Split(lines[l], @"#|//")[0].Trim();
                if (line.Length == 0) continue;
                Match header = Regex.Match(line, @"^(?:BPM(?:\s*[=＝：:]\s*|\s+)|♩\s*[=＝：:]\s*)(\d+(?:\.\d+)?)\s*$", RegexOptions.IgnoreCase);
                if (header.Success)
                {
                    result.Bpm = double.Parse(header.Groups[1].Value, CultureInfo.InvariantCulture);
                    result.HasTempoMark = true; continue;
                }
                string source = line;
                double rowStart = beat;
                // Two or more digits followed by a colon are measure labels, e.g. 05:.
                // A single-digit prefix such as 3:1 is always a note and its duration.
                line = Regex.Replace(line, @"^\s*\d{2,3}\s*[:：]\s*", "");
                line = Regex.Replace(line, @"^第\s*\d+\s*小节\s*[:：]?\s*", "");
                line = line.Replace("休止", "0:4");
                int pos = 0;
                while (pos < line.Length)
                {
                    if (char.IsWhiteSpace(line[pos]) || "|,，;；".IndexOf(line[pos]) >= 0) { pos++; continue; }
                    Match m = Regex.Match(line.Substring(pos), @"^([1-7ASDFJKL0R~～\-])(?:[:：]((?:\d+(?:\.\d+)?|\.\d+)(?:/\d+(?:\.\d+)?)?))?", RegexOptions.IgnoreCase);
                    if (!m.Success) throw new FormatException("第 " + (l + 1) + " 行无法识别：" + line.Substring(pos, Math.Min(16, line.Length - pos)));
                    char c = char.ToUpperInvariant(m.Groups[1].Value[0]);
                    double beats;
                    try { beats = m.Groups[2].Success ? Duration(m.Groups[2].Value) : defaultBeats; }
                    catch (FormatException e) { throw new FormatException("第 " + (l + 1) + " 行：" + e.Message); }
                    if (c == '~' || c == '～' || c == '-')
                    {
                        if (result.Notes.Count == 0 || result.Notes[result.Notes.Count - 1].Rest)
                            throw new FormatException("第 " + (l + 1) + " 行：延音必须接在音符后面。");
                        result.Notes[result.Notes.Count - 1].Beats += beats;
                    }
                    else
                    {
                        if (c >= '1' && c <= '7') c = DefaultKeys[c - '1'];
                        if (c == 'R') c = '0';
                        result.Notes.Add(new Note(c, beats, l + 1));
                        if (result.Notes.Count > 20000) throw new FormatException("单首乐谱最多支持 20000 个音符／休止。");
                    }
                    beat += beats;
                    pos += m.Length;
                }
                // Keep written boundaries even when a tie is merged into the last played note.
                if (beat > rowStart)
                {
                    if (!Regex.IsMatch(source, @"^(?:\d{2,3}\s*[:：]|第\s*\d+\s*小节)"))
                        source = (result.Rows.Count + 1).ToString("00") + ": " + source;
                    result.Rows.Add(new ScoreRow(source, rowStart));
                }
            }
            if (result.Bpm < 20 || result.Bpm > 400 || double.IsNaN(result.Bpm)) throw new FormatException("BPM 应在 20 到 400 之间。");
            if (result.Notes.Count == 0) throw new FormatException("没有找到可以播放的音符。");
            if (result.Seconds > 86400) throw new FormatException("单次播放总时长不能超过 24 小时。");
            return result;
        }
    }
    public interface IOutput : IDisposable
    {
        void Down(char key);
        void Up(char key);
        void ReleaseAll();
        void Validate();
    }
    public sealed class Playback
    {
        readonly object sync = new object();
        readonly ManualResetEvent wake = new ManualResetEvent(true);
        volatile bool stop, paused;
        Thread worker;
        Stopwatch clock;
        double pausedAt, pauseTotal, roundStart = -1;
        public double RoundSeconds
        {
            get
            {
                lock (sync)
                    return roundStart < 0 ? 0 : Math.Max(0, Position() - roundStart);
            }
        }
        public Action<string> Log;
        public Action<int, Note> Progress;
        public Action Finished;
        public Action<long> RoundStarted;
        public Action<char, bool> KeyEvent;
        public bool Running { get { return worker != null && worker.IsAlive; } }
        public bool Paused { get { return paused; } }
        public string PauseReason { get; private set; }
        public bool CompletedScore { get; private set; }
        public void Pause(string reason)
        {
            lock (sync)
            {
                if (!Running || paused || clock == null) return;
                pausedAt = clock.Elapsed.TotalSeconds; PauseReason = reason;
                paused = true; wake.Reset();
            }
            Say("已暂停：" + reason);
        }
        public void Resume()
        {
            lock (sync)
            {
                if (!paused || clock == null) return;
                pauseTotal += clock.Elapsed.TotalSeconds - pausedAt; paused = false; wake.Set();
            }
            Say("继续播放。");
        }
        public void Stop() { stop = true; wake.Set(); }
        void Say(string s) { if (Log != null) Log(s); }
        double Position()
        {
            lock (sync) { return (paused ? pausedAt : clock.Elapsed.TotalSeconds) - pauseTotal; }
        }
        void Until(double deadline, IOutput output, ref char held)
        {
            while (!stop)
            {
                if (paused)
                {
                    if (held != '\0') { output.Up(held); if (KeyEvent != null) KeyEvent(held, true); held = '\0'; }
                    wake.WaitOne(30); continue;
                }
                double remaining = deadline - Position();
                if (remaining <= 0) return;
                Thread.Sleep((int)Math.Max(1, Math.Min(8, remaining * 1000)));
            }
        }
        public void Start(Score score, IOutput output, double delay, bool sustain, int tapMs, int repeats, bool infinite = false)
        {
            if (Running) throw new InvalidOperationException("请先停止当前播放。");
            lock (sync)
            {
                CompletedScore = false; stop = false; paused = false; pauseTotal = 0;
                clock = null; roundStart = -1; PauseReason = ""; wake.Set();
            }
            worker = new Thread(delegate()
            {
                char held = '\0';
                try
                {
                    lock (sync) clock = Stopwatch.StartNew();
                    Say("准备播放，倒计时 " + delay.ToString("0.#") + " 秒。");
                    double deadline = delay;
                    Until(deadline, output, ref held);
                    for (long round = 0; !stop && (infinite || round < repeats); round++)
                    {
                        if (RoundStarted != null) RoundStarted(round + 1);
                        for (int i = 0; i < score.Notes.Count && !stop; i++)
                        {
                            Note note = score.Notes[i];
                            Until(deadline, output, ref held);
                            if (stop) break;
                            output.Validate();
                            if (stop) break;
                            // Initial screenshot validation may take time; start the musical clock
                            // only once it has completed, rather than rushing overdue notes.
                            if (round == 0 && i == 0) deadline = Position();
                            if (i == 0) lock (sync) roundStart = deadline;
                            if (Progress != null) Progress(i, note);
                            double duration = note.Beats * 60.0 / score.Bpm;
                            double end = deadline + duration;
                            if (!note.Rest)
                            {
                                output.Down(note.Key); held = note.Key;
                                if (KeyEvent != null) KeyEvent(held, false);
                                double hold = sustain ? duration * 0.92 : Math.Min(tapMs / 1000.0, duration * 0.8);
                                Until(deadline + hold, output, ref held);
                                if (held != '\0') { output.Up(held); if (KeyEvent != null) KeyEvent(held, true); held = '\0'; }
                            }
                            Until(end, output, ref held);
                            deadline = end;
                        }
                    }
                    CompletedScore = !stop; Say(stop ? "播放已停止。" : "播放完成。");
                }
                catch (Exception e) { Say("播放终止：" + e.Message); }
                finally
                {
                    try { output.ReleaseAll(); } catch (Exception e) { CompletedScore = false; Say("释放按键：" + e.Message); }
                    lock (sync)
                    {
                        clock.Stop();
                        if (paused) pauseTotal += clock.Elapsed.TotalSeconds - pausedAt;
                        paused = false;
                    }
                    output.Dispose();
                    if (Finished != null) Finished();
                }
            });
            worker.IsBackground = true; worker.Name = "SevenNote playback"; worker.Start();
        }
        public bool Join(int ms) { return worker == null || worker.Join(ms); }
    }
}
