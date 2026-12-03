using System;
using System.Globalization;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Допомога")]
[assembly: AssemblyDescription("Допомога з комп'ютером на відстані")]
[assembly: AssemblyProduct("Допомога")]
[assembly: AssemblyCopyright("Для особистого використання")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace Dopomoha
{
    public static class Program
    {
        private static int openWindows;

        /// <summary>
        /// Command line (optional): --helper opens the support window, --address host:port,
        /// --port N, --minimized (used by the start entry). "--install shortcut|autostart|firewall"
        /// runs one setup action with administrator rights and exits (exit code 0 on success).
        /// </summary>
        [STAThread]
        public static int Main(string[] args)
        {
            var uk = new CultureInfo("uk-UA");
            Thread.CurrentThread.CurrentUICulture = uk;
            CultureInfo.DefaultThreadCurrentUICulture = uk;

            string address = null, install = null;
            int? port = null;
            bool helper = false, minimized = false;
            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i].ToLowerInvariant())
                {
                    case "--helper": helper = true; break;
                    case "--minimized": minimized = true; break;
                    case "--address": if (i + 1 < args.Length) address = args[++i]; break;
                    case "--install": if (i + 1 < args.Length) install = args[++i].ToLowerInvariant(); break;
                    case "--port":
                        if (i + 1 < args.Length && int.TryParse(args[++i], out var p) && p > 0 && p < 65536) port = p;
                        break;
                }
            }

            if (install != null) return Install.Run(install, address, port ?? AppSettings.ListenPort) ? 0 : 1;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) => Ui.Info(null, T.UnexpectedError);

            if (helper) SupportForm.Open(port);
            else ShowWindow(new MainForm(address, minimized));
            Application.Run();
            return 0;
        }

        /// <summary>Shows a top-level window. The app ends when the last one closes.</summary>
        public static void ShowWindow(Form form)
        {
            openWindows++;
            form.FormClosed += (s, e) => { if (--openWindows == 0) Application.ExitThread(); };
            form.Show();
        }
    }
}
