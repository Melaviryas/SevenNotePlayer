using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace SevenNote
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            if (Array.IndexOf(args, "--self-test") >= 0) return SelfTests.Run();
            if (Native.IsWindows) { try { Native.SetProcessDPIAware(); } catch { } }
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += delegate(object sender, System.Threading.ThreadExceptionEventArgs e)
            { MessageBox.Show(e.Exception.Message, "七音演奏助手"); };
            bool render = args.Length >= 2 && args[0] == "--render";
            MainForm form = new MainForm(render || Array.IndexOf(args, "--design-preview") >= 0);
            if (render)
            {
                Timer timer = new Timer(); timer.Interval = 1300;
                timer.Tick += delegate
                {
                    timer.Stop();
                    using (Bitmap bitmap = new Bitmap(form.Width, form.Height)) { form.DrawToBitmap(bitmap, form.ClientRectangle); bitmap.Save(Path.GetFullPath(args[1])); }
                    form.Close();
                };
            form.Shown += delegate { if (args.Length >= 3) form.PrepareRenderPage(args[2]); timer.Start(); };
            }
            Application.Run(form); return 0;
        }
    }
}
