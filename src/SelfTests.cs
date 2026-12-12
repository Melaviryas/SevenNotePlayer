using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Text;

namespace SevenNote
{
    static class SelfTests
    {
        static int passed, failed;
        static readonly StringBuilder report = new StringBuilder();
        static void Write(string message) { Console.WriteLine(message); report.AppendLine(message); }
        static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }
        static void Test(string name, Action test)
        {
            try { test(); passed++; Write("PASS " + name); }
            catch (Exception e) { failed++; Write("FAIL " + name + ": " + e.Message); }
        }
        static void Reject(string input)
        {
            try { ScoreParser.Parse(input, 135, 1); }
            catch (FormatException) { return; }
            throw new Exception("Invalid score accepted: " + input);
        }
        sealed class Recorder : IOutput
        {
            public readonly List<string> Events = new List<string>();
            public readonly ManualResetEvent Pressed = new ManualResetEvent(false);
            public void Down(char key) { lock (Events) Events.Add("+" + key); Pressed.Set(); }
            public void Up(char key) { lock (Events) Events.Add("-" + key); }
            public void Validate() { }
            public void ReleaseAll() { lock (Events) Events.Add("release"); }
            public void Dispose() { }
        }
        public static int Run()
        {
            Test("digits and keys map identically", delegate
            {
                Score a = ScoreParser.Parse("1234567", 135, 1), b = ScoreParser.Parse("asdfjkl", 135, 1);
                for (int i = 0; i < 7; i++) Assert(a.Notes[i].Key == b.Notes[i].Key, "Mapping mismatch");
            });
            Test("embedded tempo and manual fallback", delegate
            {
                foreach (string mark in new string[] { "BPM=95", "bpm:95", "BPM 95", "♩＝95", "BPM：95" })
                {
                    Score parsed = ScoreParser.Parse("# start\n" + mark + " // tempo\nA:1", 135, 1);
                    Assert(parsed.HasTempoMark && parsed.Bpm == 95, "Tempo ignored");
                }
                Score manual = ScoreParser.Parse("# BPM=66\nA:1", 110, 1);
                Assert(!manual.HasTempoMark && manual.Bpm == 110, "Manual fallback lost");
            });
            Test("single digit duration is not stripped as measure label", delegate
            { Score s = ScoreParser.Parse("3:1 1:0.5 5:1.5 6:0.5 4:0.5", 135, 1); Assert(s.Notes.Count == 5 && s.Notes[0].Key == 'D' && s.TotalBeats == 4, "Incorrect first bar"); });
            Test("headers comments measure numbers and fractional durations", delegate
            { Score s = ScoreParser.Parse("# intro\nBPM=120\n05: D:1 A:1/2 | J:1.5 K:.5 F:.5 // first bar", 135, 1); Assert(s.Bpm == 120 && s.TotalBeats == 4 && s.Seconds == 2, "Header/duration mismatch"); });
            Test("ties merge without another key press", delegate
            { Score s = ScoreParser.Parse("F:0.5\n06：～:1 0:1 R:1 S:0.5 D:0.5", 135, 1); Assert(s.Notes.Count == 5 && s.Notes[0].Beats == 1.5 && s.Notes[1].Rest, "Tie mismatch"); });
            Test("written rows advance through ties, comments and repeated labels", delegate
            {
                Score score = ScoreParser.Parse("# 中文名: 昔涟\n# 英文名: Ripples of Past Reverie\n# 作者: HOYO-MiX\nBPM=135\n05: D:1 A:0.5 J:1.5 K:0.5 F:0.5\n# break\n\n06: ~:1 0:1 0:1 S:0.5 D:0.5 // tied\n05: A:1\n06: ~:2", 120, 1);
                Assert(score.Chinese == "昔涟" && score.English == "Ripples of Past Reverie" && score.Artist == "HOYO-MiX", "Title lost");
                Assert(score.Rows.Count == 4 && score.Rows[1].Text == "06: ~:1 0:1 0:1 S:0.5 D:0.5", "Wrong rows");
                Assert(score.RowAt(3.99) == 0 && score.RowAt(4) == 1 && score.RowAt(8) == 2 && score.RowAt(9) == 3, "Wrong boundary");
                Assert(score.Notes[4].Beats == 1.5 && score.TotalBeats == 11, "Tie changed timing");
            });
            Test("unnumbered rows use play order and preserve fractions", delegate
            {
                Score score = ScoreParser.Parse("# header\nA:1/3 S:1/3 D:1/3\n|\nF:2\n", 120, 1);
                Assert(score.Rows.Count == 2 && score.Rows[1].Text == "02: F:2" && score.RowAt(1) == 1, "Auto labels");
            });
            Test("reject absent pitch before tie", delegate { Reject("~ A"); Reject("0 ~"); });
            Test("reject bad duration and unsupported input", delegate { Reject("A:0"); Reject("A:1/0"); Reject("A:-1"); Reject("A:NaN"); Reject("X"); Reject("8"); Reject("BPM=999\nA"); });
            Test("default duration applies to unmarked notes", delegate { Score s = ScoreParser.Parse("DAJKF", 135, 0.5); Assert(s.TotalBeats == 2.5, "Default duration mismatch"); });
            Test("pause releases held key and stop finishes", delegate
            {
                Playback p = new Playback(); Recorder output = new Recorder();
                p.Start(ScoreParser.Parse("A:8", 120, 1), output, 0, true, 65, 1);
                Assert(output.Pressed.WaitOne(1500), "No note received"); p.Pause("test");
                double frozen = p.RoundSeconds;
                Thread.Sleep(80);
                Assert(Math.Abs(p.RoundSeconds - frozen) < 0.001, "Paused clock moved");
                p.Stop(); Assert(p.Join(1500), "Playback did not stop");
                Assert(output.Events.Contains("-A") && output.Events.Contains("release"), "Held key was not released");
            });
            Test("rest does not generate a key and repeats preserve order", delegate
            {
                Playback p = new Playback(); Recorder output = new Recorder();
                p.Start(ScoreParser.Parse("A:0.0625 0:0.0625 S:0.0625", 400, 1), output, 0, false, 10, 2);
                Assert(p.Join(2000), "Playback timeout");
                Assert(string.Join(",", output.Events.ToArray()) == "+A,-A,+S,-S,+A,-A,+S,-S,release", "Wrong events");
            });
            Test("stop during countdown sends no notes", delegate
            {
                Playback p = new Playback(); Recorder output = new Recorder(); p.Start(ScoreParser.Parse("A", 135, 1), output, 1, false, 65, 1); p.Stop(); Assert(p.Join(1500), "Countdown cancellation timeout"); Assert(output.Events.Count == 1 && output.Events[0] == "release", "Unexpected key event");
            });
            Test("infinite mode repeats until stop with one countdown", delegate
            {
                Playback player = new Playback(); Recorder output = new Recorder(); int rounds = 0, countdowns = 0;
                player.RoundStarted = delegate(long round) { rounds++; if (round == 4) player.Stop(); };
                player.Log = delegate(string line) { if (line.Contains("倒计时")) countdowns++; };
                player.Start(ScoreParser.Parse("F:0.0625\n06: ~:0.0625", 400, 1), output, 0, true, 65, 10, true);
                Assert(player.Join(1500), "Infinite stop timed out");
                Assert(rounds == 4 && countdowns == 1 && !player.CompletedScore, "Unexpected completion");
                Assert(string.Join(",", output.Events.ToArray()) == "+F,-F,+F,-F,+F,-F,release", "Tie or repeat retriggered incorrectly");
            });
            Test("finite ten means ten total performances", delegate
            {
                Playback player = new Playback(); Recorder output = new Recorder(); int rounds = 0, presses = 0, releases = 0;
                player.RoundStarted = delegate(long round) { rounds++; };
                player.KeyEvent = delegate(char key, bool up) { if (up) releases++; else presses++; };
                player.Start(ScoreParser.Parse("A:0.0625", 400, 1), output, 0, false, 10, 10);
                Assert(player.Join(2000) && player.CompletedScore && rounds == 10 && presses == 10 && releases == 10, "Wrong total");
            });
            string scratch = Path.Combine(Path.GetTempPath(), "SevenNoteTest_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                Test("session picker scope and valid import", delegate
                {
                    string folder = Path.Combine(scratch, "scores"); Directory.CreateDirectory(folder);
                    string inside = Path.Combine(folder, "Song.TXT"), outside = Path.Combine(scratch, "Song.TXT");
                    File.WriteAllText(inside, "A"); File.WriteAllText(outside, "S"); string text;
                    SongList list = new SongList(folder); Assert(list.Paths.Count == 0, "Picker scanned at startup");
                    Assert(list.Read(inside, 135, 1, out text).Notes[0].Key == 'A' && list.Register(inside) == 0, "Valid import");
                    Assert(list.Register(inside) == 0 && list.Register(outside) == -1 && list.Paths.Count == 1, "Outside path or duplicate accepted");
                    Assert(list.Register(Path.Combine(folder, "sub", "nested.txt")) == -1 && list.Register(Path.Combine(folder, "sample.score")) == -1, "Wrong folder or extension accepted");
                    File.WriteAllText(inside, "X!"); bool rejected = false;
                    try { list.Read(inside, 135, 1, out text); } catch (FormatException) { rejected = true; }
                    Assert(rejected && new SongList(folder).Paths.Count == 0, "Invalid import or stale session");
                });
                Test("automatic general and diagnostic logs retain exactly two app launches", delegate
                {
                    string folder = Path.Combine(scratch, "logs");
                    SessionFiles first = new SessionFiles(folder); first.Append(false, "first");
                    string manual = Path.Combine(folder, "log_20261209_071530.txt"); File.WriteAllText(manual, "manual export");
                    SessionFiles second = new SessionFiles(folder); second.Append(false, "second"); second.Append(true, "send error 5");
                    Assert(second.Previous(false, false) == "first" && second.Previous(true, true) == "", "Channels mixed");
                    SessionFiles third = new SessionFiles(folder); third.Append(false, "third"); first.Append(false, "old writer");
                    Assert(third.Previous(false, false) == "second" && third.Previous(true, false) == "send error 5", "Wrong previous session");
                    Assert(Directory.GetFiles(folder, "auto_*_log.txt").Length == 2 && Directory.GetFiles(folder, "*.session").Length == 2 && File.ReadAllText(manual) == "manual export", "Rotation changed wrong files");
                });
                Test("disabled autosave preserves manual export and skips disabled interval", delegate
                {
                    string folder = Path.Combine(scratch, "toggles"); SessionFiles first = new SessionFiles(folder); LogBuffer buffer = new LogBuffer();
                    buffer.Add("memory-only", false); buffer.Flush(first, false);
                    Assert(Directory.GetFiles(folder, "*.txt").Length == 0 && buffer.Snapshot(false).Contains("memory-only"), "Off still wrote a file");
                    buffer.Add("saved", true); buffer.Add("off-again", false); buffer.Flush(first, false);
                    SessionFiles second = new SessionFiles(folder);
                    string saved = second.Previous(false, false);
                    Assert(saved.Contains("saved") && !saved.Contains("memory-only") && !saved.Contains("off-again"), "Autosave interval incorrect");
                    Assert(new SessionFiles(folder).Previous(false, false) == "", "Skipped launch reported as last launch");
                    Assert(SessionFiles.ExportName(false, new DateTime(2026,12,9,7,15,30)) == "log_20261209_071530.txt", "Export filename");
                });
                Test("manual export includes entries before the live view limit", delegate
                {
                    LogBuffer buffer = new LogBuffer();
                    for (int n = 0; n < 600; n++) buffer.Add("event[" + n + "]", false);
                    Assert(!buffer.Snapshot(true).Contains("event[0]") && buffer.Snapshot(false).Contains("event[0]") && buffer.Snapshot(true).Contains("event[599]"), "Manual export truncated");
                });
            }
            finally { Directory.Delete(scratch, true); }
            string root = AppDomain.CurrentDomain.BaseDirectory;
            Test("packaged example scores parse", delegate
            {
                foreach (string path in Directory.GetFiles(Path.Combine(root, "scores"), "*.txt"))
                    Assert(ScoreParser.Parse(File.ReadAllText(path), 135, 1).Notes.Count > 0, "Empty sample");
            });
            using (Bitmap source = new Bitmap(Path.Combine(root, "assets", "keyboard.png")))
            {
                ButtonRecognizer vision = new ButtonRecognizer(source);
                Test("reference keyboard is recognized", delegate
                {
                    Recognition r = vision.Find(source);
                    Assert(r != null && r.Points.Length == 7, "No seven-button match");
                    Assert(Math.Abs(r.Points[0].X - 243) < 12 && Math.Abs(r.Points[0].Y - 72) < 10, "Wrong location");
                    Assert(vision.Check(source, r.Points) > 0.77, "Tracking failed");
                });
                Test("scaled keyboard relocated in a window is recognized", delegate
                {
                    using (Bitmap scene = new Bitmap(1600, 900))
                    {
                        using (Graphics g = Graphics.FromImage(scene)) { g.Clear(Color.FromArgb(78, 106, 122)); g.DrawImage(source, new Rectangle(170, 680, 1204, 161)); }
                        Recognition r = vision.Find(scene);
                        Point[] expected = new Point[7];
                        for (int k = 0; k < 7; k++) expected[k] = new Point((int)Math.Round(170 + ButtonRecognizer.ReferenceX[k] * 0.8), (int)Math.Round(680 + 72 * 0.8));
                        Assert(r != null, "Scaled match failed; tracking at expected coordinates = " + vision.Check(scene, expected));
                        Assert(Math.Abs(r.Points[0].X - (170 + 243 * 0.8)) < 14 && Math.Abs(r.Points[0].Y - (680 + 72 * 0.8)) < 12, "Wrong scaled position");
                    }
                });
                Test("blank scene is not mistaken for the instrument", delegate
                {
                    using (Bitmap blank = new Bitmap(1000, 600))
                    {
                        using (Graphics g = Graphics.FromImage(blank)) g.Clear(Color.Beige);
                        Assert(vision.Find(blank) == null, "False positive");
                    }
                });
                Test("smaller keyboard with a different translation is recognized", delegate
                {
                    using (Bitmap scene = new Bitmap(1400, 900))
                    {
                        using (Graphics g = Graphics.FromImage(scene)) { g.Clear(Color.FromArgb(45, 66, 84)); g.DrawImage(source, new Rectangle(250, 710, 903, 121)); }
                        Recognition r = vision.Find(scene); Assert(r != null, "Small scaled match failed");
                        Assert(Math.Abs(r.Points[0].X - (250 + 243 * 0.6)) < 16, "Wrong small scaled position");
                    }
                });
                Test("reference tracking rejects a hidden keyboard", delegate
                {
                    Point[] points = new Point[7]; for (int k = 0; k < 7; k++) points[k] = new Point(ButtonRecognizer.ReferenceX[k], 72);
                    using (Bitmap hidden = new Bitmap(source.Width, source.Height))
                    { using (Graphics g = Graphics.FromImage(hidden)) g.Clear(Color.White); Assert(vision.Check(hidden, points) < 0.77, "Hidden instrument still tracked"); }
                });
            }
            Write("RESULT " + passed + " passed, " + failed + " failed");
            File.WriteAllText(Path.Combine(root, "self-test-results.txt"), report.ToString(), new UTF8Encoding(true));
            return failed == 0 ? 0 : 1;
        }
    }
}
