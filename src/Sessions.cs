using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace SevenNote
{
    // Only direct TXT imports enter the picker. Reload an entry from disk when selected.
    internal sealed class SongList
    {
        public readonly string Folder;
        public readonly List<string> Paths = new List<string>();
        public SongList(string folder) { Folder = Path.GetFullPath(folder); }
        public Score Read(string path, double bpm, double beats, out string content)
        {
            content = File.ReadAllText(path, Encoding.UTF8);
            return ScoreParser.Parse(content, bpm, beats);
        }
        public int Register(string path)
        {
            path = Path.GetFullPath(path);
            if (!string.Equals(Path.GetDirectoryName(path), Folder, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase)) return -1;
            int index = Paths.FindIndex(delegate(string old) { return string.Equals(old, path, StringComparison.OrdinalIgnoreCase); });
            if (index >= 0) return index;
            Paths.Add(path);
            return Paths.Count - 1;
        }
    }

    // A marker also represents a launch with automatic saving switched off.
    // Different open instances never append to the same session's file.
    internal sealed class SessionFiles
    {
        readonly string folder, id, previous;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        static readonly Mutex Gate = new Mutex(false, "SevenNotePlayer_AutoLogs_v2");
        static void Exclusive(Action work)
        {
            try { Gate.WaitOne(); } catch (AbandonedMutexException) { }
            try { work(); } finally { Gate.ReleaseMutex(); }
        }
        public SessionFiles(string directory)
        {
            folder = directory;
            string current = null, last = null;
            Exclusive(delegate
            {
                Directory.CreateDirectory(folder);
                List<string> ids = new List<string>();
                foreach (string path in Directory.GetFiles(folder, "auto_*.session"))
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    long number;
                    if (name.Length == 24 && long.TryParse(name.Substring(5), NumberStyles.None, CultureInfo.InvariantCulture, out number)) ids.Add(name);
                }
                ids.Sort(StringComparer.Ordinal);
                long tick = DateTime.UtcNow.Ticks;
                if (ids.Count > 0)
                {
                    last = ids[ids.Count - 1];
                    tick = Math.Max(tick, long.Parse(last.Substring(5), CultureInfo.InvariantCulture) + 1);
                }
                current = "auto_" + tick.ToString("D19", CultureInfo.InvariantCulture);
                using (File.Open(Marker(current), FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { }
                for (int i = 0; i + 1 < ids.Count; i++)
                {
                    File.Delete(Data(ids[i], false)); File.Delete(Data(ids[i], true)); File.Delete(Marker(ids[i]));
                }
            });
            id = current; previous = last;
        }
        string Marker(string key) { return Path.Combine(folder, key + ".session"); }
        string Data(string key, bool test) { return Path.Combine(folder, key + (test ? "_test.txt" : "_log.txt")); }
        public bool IsReserved(string path)
        {
            return string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)
                && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path), @"^auto_\d{19}(?:\.session|_(?:test|log)\.txt)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        public void Append(bool test, string data)
        {
            Exclusive(delegate
            {
                if (!File.Exists(Marker(id))) return; // Two newer launches have superseded this one.
                using (FileStream stream = File.Open(Data(id, test), FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
                {
                    long start = stream.Seek(0, SeekOrigin.End);
                    byte[] bytes = Utf8.GetBytes(data);
                    try { stream.Write(bytes, 0, bytes.Length); stream.Flush(); }
                    catch { stream.SetLength(start); throw; }
                }
            });
        }
        public void Clear(bool test) { Exclusive(delegate { File.Delete(Data(id, test)); }); }
        public string Previous(bool test, bool tail)
        {
            string value = "";
            Exclusive(delegate
            {
                if (previous == null || !File.Exists(Data(previous, test))) return;
                using (FileStream file = File.Open(Data(previous, test), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    bool clipped = tail && file.Length > 96000;
                    if (clipped) file.Seek(-96000, SeekOrigin.End);
                    using (StreamReader reader = new StreamReader(file, Utf8))
                    {
                        if (clipped) reader.ReadLine();
                        value = reader.ReadToEnd();
                    }
                }
            });
            return value;
        }
        public static string ExportName(bool test, DateTime at)
        { return (test ? "test_" : "log_") + at.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + ".txt"; }
    }

    internal sealed class LogBuffer
    {
        readonly object sync = new object();
        readonly List<string> lines = new List<string>();
        readonly StringBuilder pending = new StringBuilder();
        int version;
        public int Version { get { lock (sync) return version; } }
        public void Add(string message, bool save)
        {
            string line = DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + Environment.NewLine;
            lock (sync)
            {
                lines.Add(line); version++;
                if (save) pending.Append(line);
            }
        }
        public string Snapshot(bool tail)
        {
            lock (sync)
            {
                int first = tail ? Math.Max(0, lines.Count - 450) : 0;
                StringBuilder result = new StringBuilder();
                for (int i = first; i < lines.Count; i++) result.Append(lines[i]);
                return result.ToString();
            }
        }
        public void Flush(SessionFiles files, bool test)
        {
            string batch;
            lock (sync) { if (pending.Length == 0) return; batch = pending.ToString(); pending.Length = 0; }
            try { files.Append(test, batch); }
            catch { lock (sync) pending.Insert(0, batch); throw; }
        }
        public void Clear()
        {
            lock (sync) { lines.Clear(); pending.Length = 0; version++; }
        }
    }
}
