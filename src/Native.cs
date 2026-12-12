using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace SevenNote
{
    public sealed class Target
    {
        public IntPtr Handle;
        public uint ProcessId;
        public string Title;
        public override string ToString() { return Title; }
    }
    public static class Native
    {
        public static bool IsWindows { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        public delegate bool WindowCallback(IntPtr hwnd, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback, IntPtr data);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int size);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint id);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd, ref POINT point);
        [DllImport("user32.dll", SetLastError = true)] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
        [DllImport("user32.dll", EntryPoint = "PostMessageW", SetLastError = true)] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr wp, IntPtr lp);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint key, uint type);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort Vk, Scan; public uint Flags, Time; public UIntPtr Extra; }
        [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra; }
        [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public KEYBDINPUT Keyboard; [FieldOffset(0)] public MOUSEINPUT Mouse; }
        [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint Type; public UNION Value; }
        [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [StructLayout(LayoutKind.Sequential)] struct GUITHREADINFO
        {
            public uint Size, Flags;
            public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
            public RECT CaretRect;
        }
        [DllImport("user32.dll", SetLastError = true)] static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder text, int size);
        static string Hwnd(IntPtr window) { return "0x" + window.ToInt64().ToString("X"); }
        static string Describe(IntPtr window)
        {
            if (window == IntPtr.Zero) return "无";
            uint pid; uint thread = GetWindowThreadProcessId(window, out pid);
            StringBuilder name = new StringBuilder(256); GetClassName(window, name, name.Capacity);
            return Hwnd(window) + "  " + name + "  PID=" + pid + "  TID=" + thread;
        }
        static string Focus(uint thread, IntPtr selected)
        {
            GUITHREADINFO info = new GUITHREADINFO(); info.Size = (uint)Marshal.SizeOf(typeof(GUITHREADINFO));

            if (!GetGUIThreadInfo(thread, ref info)) return "读取失败 · Win32 " + Marshal.GetLastWin32Error();
            IntPtr focus = info.Focus;
            return Describe(focus) + (focus == IntPtr.Zero ? "" : focus == selected ? "（与所选窗口一致）" : "（与所选窗口不同）");
        }
        public static string FocusReport(Target target)
        {
            if (!IsWindows || target == null) return "请在运行页选择 Windows 目标窗口。";
            uint pid; uint thread = GetWindowThreadProcessId(target.Handle, out pid);
            if (thread == 0 || pid != target.ProcessId) return "所选窗口已经失效。";
            IntPtr fg = GetForegroundWindow();
            return "所选窗口 " + target.Title + "  " + Describe(target.Handle)
                + "\r\n    系统前台窗口 " + Describe(fg)
                + "\r\n    前台键盘焦点 " + Focus(0, target.Handle)
                + "\r\n    目标线程焦点 " + Focus(thread, target.Handle);
        }
        public static List<Target> ListTargets()
        {
            List<Target> result = new List<Target>();
            if (!IsWindows) return result;
            uint own = (uint)Process.GetCurrentProcess().Id;
            EnumWindows(delegate(IntPtr h, IntPtr unused)
            {
                if (!IsWindowVisible(h)) return true;
                uint pid; GetWindowThreadProcessId(h, out pid);
                StringBuilder text = new StringBuilder(1024); GetWindowText(h, text, text.Capacity);
                if (pid != own && text.Length > 0) result.Add(new Target { Handle = h, ProcessId = pid, Title = text.ToString() });
                return true;
            }, IntPtr.Zero);
            result.Sort(delegate(Target a, Target b) { return string.Compare(a.Title, b.Title, StringComparison.CurrentCultureIgnoreCase); });
            return result;
        }
        public static Size Validate(Target target)
        {
            if (!IsWindows) throw new InvalidOperationException("实际截图和按键功能需要 Windows。");
            if (target == null) throw new InvalidOperationException("请先在运行页选择目标窗口。");
            if (!IsWindow(target.Handle)) throw new InvalidOperationException("目标窗口已关闭，请重新选择。");
            uint pid; GetWindowThreadProcessId(target.Handle, out pid);
            if (pid != target.ProcessId) throw new InvalidOperationException("目标进程已经改变，请重新选择窗口。");
            if (IsIconic(target.Handle)) throw new InvalidOperationException("游戏窗口已最小化，请恢复窗口。");
            RECT r;
            if (!GetClientRect(target.Handle, out r) || r.Right <= 0 || r.Bottom <= 0 || r.Right > 8192 || r.Bottom > 8192)
                throw new InvalidOperationException("无法取得有效的窗口尺寸。");
            return new Size(r.Right, r.Bottom);
        }
        public static Bitmap Capture(Target target)
        {
            Size size = Validate(target);
            Bitmap image = new Bitmap(size.Width, size.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            try
            {
                bool ok;
                using (Graphics g = Graphics.FromImage(image))
                {
                    IntPtr dc = g.GetHdc();
                    try { ok = PrintWindow(target.Handle, dc, 3); }
                    finally { g.ReleaseHdc(dc); }
                }
                if (!ok || LooksBlank(image))
                {
                    if (GetForegroundWindow() != target.Handle)
                        throw new InvalidOperationException("后台截图不可用；请切回游戏，再测试截图。");
                    POINT origin = new POINT();
                    if (!ClientToScreen(target.Handle, ref origin)) throw new InvalidOperationException("无法取得游戏窗口位置。");
                    using (Graphics g = Graphics.FromImage(image)) g.CopyFromScreen(origin.X, origin.Y, 0, 0, size);
                    if (LooksBlank(image)) throw new InvalidOperationException("截图为空，请尝试窗口化或无边框模式。");
                }
                return image;
            }
            catch { image.Dispose(); throw; }
        }
        static bool LooksBlank(Bitmap bmp)
        {
            int min = 255, max = 0;
            for (int y = 1; y < bmp.Height; y += Math.Max(1, bmp.Height / 18))
                for (int x = 1; x < bmp.Width; x += Math.Max(1, bmp.Width / 24))
                {
                    Color c = bmp.GetPixel(x, y); int v = (c.R + c.G + c.B) / 3; min = Math.Min(min, v); max = Math.Max(max, v);
                }
            return max - min < 8;
        }
        public static void SendKey(char key, bool up)
        {
            INPUT input = new INPUT(); input.Type = 1;
            input.Value.Keyboard = new KEYBDINPUT { Scan = (ushort)MapVirtualKey((uint)key, 0), Flags = up ? 10u : 8u };
            if (SendInput(1, new INPUT[] { input }, Marshal.SizeOf(typeof(INPUT))) != 1)
            {
                int code = Marshal.GetLastWin32Error();
                throw InputError("SendInput " + key + (up ? " 松开" : " 按下"), code);
            }
        }
        public static IntPtr Coordinates(Point p) { return new IntPtr(unchecked((int)(((uint)p.Y << 16) | ((uint)p.X & 0xffff)))); }
        static Win32Exception InputError(string action, int code)
        {
            string detail = code == 0 ? "系统未提供进一步原因" : new Win32Exception(code).Message;
            return new Win32Exception(code, action + " 失败 · Win32 " + code + " · " + detail);
        }
        public static void SendMessage(Target t, uint message, IntPtr wp, IntPtr lp, Action<string> trace)
        {
            string label = null;
            if (trace != null)
                label = "PostMessage → " + Hwnd(t.Handle) + "  消息 0x" + message.ToString("X4")
                    + "  wParam=0x" + wp.ToInt64().ToString("X") + "  lParam=0x" + unchecked((uint)lp.ToInt64()).ToString("X");
            if (!PostMessage(t.Handle, message, wp, lp))
            {
                int code = Marshal.GetLastWin32Error();
                throw InputError(label ?? ("PostMessage 0x" + message.ToString("X4") + " → " + Hwnd(t.Handle)), code);
            }
            if (trace != null) trace(label + "  已入队");
        }
    }
    public enum OutputMode { ForegroundKeys, BackgroundKeys, BackgroundClicks }
    public sealed class WindowOutput : IOutput
    {
        readonly Target target;
        readonly OutputMode mode;
        readonly string mapping;
        readonly Size size;
        readonly Point[] points;
        Action initialCheck;
        readonly Action<string> trace;
        bool firstValidation = true;
        readonly HashSet<char> held = new HashSet<char>();
        public WindowOutput(Target t, OutputMode m, string keys, Point[] locations, Action check, Action<string> diagnostics = null)
        {
            target = t; mode = m; mapping = keys; size = Native.Validate(t); initialCheck = check; trace = diagnostics;
            points = locations == null ? null : (Point[])locations.Clone();
            if (mode == OutputMode.BackgroundClicks && (points == null || points.Length != 7))
                throw new InvalidOperationException("请先在按钮识别页定位七个音符。");
        }
        public void Validate()
        {
            if (firstValidation && trace != null)
            {
                firstValidation = false;
                trace("倒计时结束 · 输入前检查\r\n    " + Native.FocusReport(target));
            }
            if (Native.Validate(target) != size) throw new InvalidOperationException("游戏窗口尺寸改变，已停止；请重新校准。");
            if (mode == OutputMode.ForegroundKeys && Native.GetForegroundWindow() != target.Handle)
                throw new InvalidOperationException("游戏失去前台焦点，已停止，避免向其他软件输入。");
            if (initialCheck != null) { Action check = initialCheck; check(); initialCheck = null; }
        }
        int Index(char key) { int i = ScoreParser.DefaultKeys.IndexOf(key); if (i < 0) throw new InvalidOperationException("无效音符。"); return i; }
        public void Down(char key)
        {
            if (trace != null) trace("音符 " + (Index(key) + 1) + " · 发送前窗口快照\r\n    " + Native.FocusReport(target));
            Validate(); int i = Index(key); char actual = mapping[i];
            // Track before sending, so cleanup also covers a partially completed click.
            held.Add(key);
            if (mode == OutputMode.ForegroundKeys) { Native.SendKey(actual, false); if (trace != null) trace("SendInput " + actual + " 按下 · 已提交 1 个输入事件"); }
            else if (mode == OutputMode.BackgroundKeys)
                Native.SendMessage(target, 0x0100, new IntPtr(actual), new IntPtr(1 | ((int)Native.MapVirtualKey(actual, 0) << 16)), trace);
            else
            {
                if (trace != null) trace("客户区点击坐标 " + points[i].X + ", " + points[i].Y);
                Native.SendMessage(target, 0x0200, IntPtr.Zero, Native.Coordinates(points[i]), trace);
                Native.SendMessage(target, 0x0201, new IntPtr(1), Native.Coordinates(points[i]), trace);
            }
        }
        public void Up(char key)
        {
            if (!held.Contains(key)) return;
            int i = Index(key); char actual = mapping[i];
            if (mode == OutputMode.ForegroundKeys) { Native.SendKey(actual, true); if (trace != null) trace("SendInput " + actual + " 松开 · 已提交 1 个输入事件"); }
            else
            {
                uint pid;
                if (Native.IsWindow(target.Handle) && Native.GetWindowThreadProcessId(target.Handle, out pid) != 0 && pid == target.ProcessId)
                {
                    if (mode == OutputMode.BackgroundKeys)
                        Native.SendMessage(target, 0x0101, new IntPtr(actual), new IntPtr(unchecked((int)(0xc0000001u | (Native.MapVirtualKey(actual, 0) << 16)))), trace);
                    else Native.SendMessage(target, 0x0202, IntPtr.Zero, Native.Coordinates(points[i]), trace);
                }
                else if (trace != null) trace("松开未投递 · 原目标窗口已失效");
            }
            held.Remove(key);
        }
        public void ReleaseAll()
        {
            Exception error = null;
            foreach (char c in new List<char>(held)) { try { Up(c); } catch (Exception e) { error = e; } }
            if (error != null) throw error;
        }
        public void Dispose() { }
    }
}
